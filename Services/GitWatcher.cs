using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Glint.Services;

public enum GitEventKind { Commit, Push, Incoming }

public sealed record GitEvent(GitEventKind Kind, string Repo, string Branch, string Title, string Body, string? Url);

/// <summary>
/// Git repolarını izler:
/// • Senin commit/push'ların: tüm repolarda, git'in kendi kayıtlarından (.git/logs) anında.
/// • GitHub'dan gelen commit'ler: sadece şu an çalıştığın repoda; ~3 dk'da bir "git ls-remote" ile bakılır,
///   yeni commit varsa o dal fetch edilir (GitHub Desktop/VS Code'un arka planda yaptığının aynısı, çalışma
///   dosyalarına dokunmaz). Başka bir aracın yaptığı fetch de yakalanır.
/// </summary>
public sealed class GitWatcher
{
    const string ZeroSha = "0000000000000000000000000000000000000000";
    static readonly TimeSpan ActiveWindow = TimeSpan.FromHours(2);
    static readonly TimeSpan PollInterval = TimeSpan.FromMinutes(3);
    // Erişilemeyen repo (git'te GitHub girişi yok, ağ yok): her seferinde git ve kimlik yöneticisini boşuna açma
    static readonly TimeSpan RetryAfterFailure = TimeSpan.FromMinutes(30);

    sealed class Repo
    {
        public Repo(string root, string gitDir)
        {
            Root = root;
            GitDir = gitDir;
        }

        public string Root { get; }
        public string GitDir { get; }
        public string Name => Path.GetFileName(Root.TrimEnd('\\'));
        public DateTime ClaudeActivityUtc;
        public FileSystemWatcher? Watcher;
        public Timer? Settle;
        public readonly ConcurrentDictionary<string, long> Offsets = new(StringComparer.OrdinalIgnoreCase);
        public string? WebUrl;
    }

    readonly Dispatcher _dispatcher;
    readonly ConcurrentDictionary<string, Repo> _repos = new(StringComparer.OrdinalIgnoreCase);
    readonly ConcurrentDictionary<string, DateTime> _retryAfterUtc = new(StringComparer.OrdinalIgnoreCase);
    Timer? _pollTimer;
    int _polling;

    public GitWatcher(Dispatcher dispatcher) => _dispatcher = dispatcher;

    public event Action<GitEvent>? Event;

    /// <summary>Çalışılan repoya GitHub'dan gelen commit'ler için düzenli kontrol yapılsın mı.</summary>
    public bool PollIncoming { get; set; } = true;

    /// <summary>Tam ekran oyun/video sırasında kontrol yapılmaz (ağa çıkmaz, süreç açmaz).</summary>
    public bool Paused { get; set; }

    public void Start()
    {
        Task.Run(() =>
        {
            foreach (var root in DiscoverRepositories())
            {
                try { AddRepo(root); }
                catch (Exception ex) { App.Log(ex); }
            }
        });
        _pollTimer = new Timer(_ => PollActiveRepo(), null, TimeSpan.FromSeconds(20), PollInterval);
    }

    /// <summary>Bir Claude oturumu bu klasörde çalışıyor: repoyu izlemeye al ve "aktif" say.</summary>
    public void NoteActivity(string? path) => Task.Run(() =>
    {
        string? root = FindRepoRoot(path);
        if (root == null) return;
        try
        {
            var repo = AddRepo(root);
            if (repo != null) repo.ClaudeActivityUtc = DateTime.UtcNow;
        }
        catch (Exception ex)
        {
            App.Log(ex);
        }
    });

    /// <summary>Ayarlarda göstermek için: şu an çalışılan repo ve dalı.</summary>
    public string? ActiveRepoSummary()
    {
        var repo = ActiveRepo();
        return repo == null ? null : $"{repo.Name} ({CurrentBranch(repo) ?? "?"})";
    }

    // ---------------------------------------------------------------- repoları bulma

    static IEnumerable<string> DiscoverRepositories()
    {
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var roots = new[]
        {
            Path.Combine(documents, "GitHub"),                      // GitHub Desktop'ın varsayılanı
            Path.Combine(profile, "Documents", "GitHub"),
            Path.Combine(profile, "OneDrive", "Documents", "GitHub"),
            Path.Combine(profile, "source", "repos"),               // Visual Studio
            Path.Combine(profile, "Projects"),
        };

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in roots.Where(Directory.Exists))
        {
            IEnumerable<string> children;
            try { children = Directory.EnumerateDirectories(root); }
            catch { continue; }
            foreach (var dir in children)
            {
                if (IsRepoRoot(dir) && seen.Add(dir)) yield return dir;
            }
        }
    }

    static bool IsRepoRoot(string dir) =>
        Directory.Exists(Path.Combine(dir, ".git")) || File.Exists(Path.Combine(dir, ".git"));

    static string? FindRepoRoot(string? path)
    {
        for (var dir = path; !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
        {
            if (IsRepoRoot(dir)) return dir;
        }
        return null;
    }

    Repo? AddRepo(string root)
    {
        root = Path.GetFullPath(root).TrimEnd('\\');
        if (_repos.TryGetValue(root, out var existing)) return existing;

        string? gitDir = ResolveGitDir(root);
        if (gitDir == null) return null;

        var repo = new Repo(root, gitDir);
        if (!_repos.TryAdd(root, repo)) return _repos[root];

        // Repoya hiçbir şey yazmıyoruz: kayıt klasörü yoksa (çok nadir) sadece etkinlik takibi yapılır
        string logs = Path.Combine(gitDir, "logs");
        if (!Directory.Exists(logs)) return repo;

        // Mevcut kayıtlar "yeni" değildir: izlemeye şimdiki uzunluklarından başla
        foreach (var file in Directory.EnumerateFiles(logs, "*", SearchOption.AllDirectories))
            repo.Offsets[file] = new FileInfo(file).Length;

        repo.WebUrl = WebUrl(RunGit(root, "config --get remote.origin.url")?.Trim());
        repo.Watcher = new FileSystemWatcher(logs)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
        };
        repo.Watcher.Changed += (_, _) => Schedule(repo);
        repo.Watcher.Created += (_, _) => Schedule(repo);
        repo.Watcher.EnableRaisingEvents = true;
        return repo;
    }

    /// <summary>.git klasör ya da (worktree/submodule için) "gitdir: ..." içeren dosya olabilir.</summary>
    static string? ResolveGitDir(string root)
    {
        string dotGit = Path.Combine(root, ".git");
        if (Directory.Exists(dotGit)) return dotGit;
        if (!File.Exists(dotGit)) return null;
        var line = File.ReadAllLines(dotGit).FirstOrDefault(l => l.StartsWith("gitdir:"));
        if (line == null) return null;
        string path = line["gitdir:".Length..].Trim();
        return Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(root, path));
    }

    void Schedule(Repo repo)
    {
        if (repo.Settle == null) repo.Settle = new Timer(_ => ProcessLogs(repo), null, 400, Timeout.Infinite);
        else repo.Settle.Change(400, Timeout.Infinite);
    }

    // ---------------------------------------------------------------- kayıtları okuma

    // Arka plan thread'i: yeni eklenen reflog satırlarını işle
    void ProcessLogs(Repo repo)
    {
        try
        {
            string logs = Path.Combine(repo.GitDir, "logs");
            string head = Path.Combine(logs, "HEAD");
            string remotes = Path.Combine(logs, "refs", "remotes");

            var files = new List<string>();
            if (File.Exists(head)) files.Add(head);
            if (Directory.Exists(remotes)) files.AddRange(Directory.EnumerateFiles(remotes, "*", SearchOption.AllDirectories));

            foreach (var file in files)
            {
                foreach (var line in NewLines(repo, file))
                {
                    var ev = file == head ? ParseHeadLine(repo, line) : ParseRemoteLine(repo, file, remotes, line);
                    if (ev != null) _dispatcher.InvokeAsync(() => Event?.Invoke(ev));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // dosya o an yazılıyor; bir sonraki değişiklikte tekrar okunur
        }
        catch (Exception ex)
        {
            App.Log(ex);
        }
    }

    static IEnumerable<string> NewLines(Repo repo, string file)
    {
        long length = new FileInfo(file).Length;
        long offset = repo.Offsets.GetValueOrDefault(file, 0);
        if (length < offset) offset = 0; // kayıt temizlenmiş/yeniden yazılmış
        if (length == offset) return Array.Empty<string>();

        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        stream.Seek(offset, SeekOrigin.Begin);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        string text = reader.ReadToEnd();
        repo.Offsets[file] = length;
        return text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>Reflog satırı: "eski yeni Ad &lt;eposta&gt; zaman dilim\tmesaj".</summary>
    static (string Old, string New, string Message)? SplitLine(string line)
    {
        int tab = line.IndexOf('\t');
        if (tab < 0) return null;
        var parts = line[..tab].Split(' ');
        return parts.Length < 2 ? null : (parts[0], parts[1], line[(tab + 1)..].Trim());
    }

    GitEvent? ParseHeadLine(Repo repo, string line)
    {
        if (SplitLine(line) is not { } entry || !entry.Message.StartsWith("commit")) return null;

        // "commit: mesaj", "commit (amend): mesaj", "commit (initial): mesaj", "commit (merge): mesaj"
        int colon = entry.Message.IndexOf(':');
        string message = colon >= 0 ? entry.Message[(colon + 1)..].Trim() : entry.Message;
        string kind = entry.Message.StartsWith("commit (amend)") ? "Commit düzeltildi" : "Commit";
        string branch = CurrentBranch(repo) ?? "";
        return new GitEvent(GitEventKind.Commit, repo.Name, branch, $"{kind} · {repo.Name}", message,
            repo.WebUrl == null ? null : $"{repo.WebUrl}/tree/{branch}");
    }

    GitEvent? ParseRemoteLine(Repo repo, string file, string remotesFolder, string line)
    {
        if (SplitLine(line) is not { } entry || entry.Old == entry.New) return null;

        // logs/refs/remotes/<uzak>/<dal...>
        var relative = Path.GetRelativePath(remotesFolder, file).Replace('\\', '/');
        int slash = relative.IndexOf('/');
        if (slash < 0) return null;
        string branch = relative[(slash + 1)..];

        if (entry.Message == "update by push")
        {
            if (entry.Old == ZeroSha)
                return new GitEvent(GitEventKind.Push, repo.Name, branch, $"Push edildi · {repo.Name}",
                    $"Yeni dal GitHub'a gönderildi: {branch}", repo.WebUrl == null ? null : $"{repo.WebUrl}/tree/{branch}");

            int count = int.TryParse(RunGit(repo.Root, $"rev-list --count {entry.Old}..{entry.New}")?.Trim(), out int c) ? c : 1;
            string last = RunGit(repo.Root, $"log -1 --format=%s {entry.New}")?.Trim() ?? "";
            string body = count > 1 ? $"{count} commit gönderildi · son: {last}" : last;
            return new GitEvent(GitEventKind.Push, repo.Name, branch, $"Push edildi · {repo.Name}/{branch}", body,
                repo.WebUrl == null ? null : $"{repo.WebUrl}/compare/{entry.Old}...{entry.New}");
        }

        if (entry.Message.StartsWith("fetch") || entry.Message.StartsWith("pull"))
        {
            // Sadece çalıştığın repo ve dal; yeni açılan uzak dallar ilgilendirmez
            if (entry.Old == ZeroSha || ActiveRepo() != repo || branch != CurrentBranch(repo)) return null;

            var commits = RunGit(repo.Root, $"log --format=%an%x1f%s -n 3 {entry.Old}..{entry.New}")?
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(l => l.Split('\x1f'))
                .Where(p => p.Length == 2)
                .ToList();
            if (commits == null || commits.Count == 0) return null;

            int count = int.TryParse(RunGit(repo.Root, $"rev-list --count {entry.Old}..{entry.New}")?.Trim(), out int c) ? c : commits.Count;
            string body = $"{commits[0][0]}: {commits[0][1]}" + (count > 1 ? $" · +{count - 1} commit daha" : "");
            return new GitEvent(GitEventKind.Incoming, repo.Name, branch, $"Yeni commit · {repo.Name}/{branch}", body,
                repo.WebUrl == null ? null : count > 1 ? $"{repo.WebUrl}/compare/{entry.Old}...{entry.New}" : $"{repo.WebUrl}/commit/{entry.New}");
        }
        return null;
    }

    // ---------------------------------------------------------------- çalışılan repo ve GitHub kontrolü

    /// <summary>
    /// Şu an çalışılan repo: son git işlemi (.git/logs/HEAD), editör/GitHub Desktop'ın dokunduğu .git/index
    /// ve Claude oturumu etkinliği içinde en yeni olanı (son 2 saat).
    /// </summary>
    Repo? ActiveRepo()
    {
        Repo? best = null;
        DateTime bestTime = DateTime.MinValue;
        foreach (var repo in _repos.Values)
        {
            var time = new[]
            {
                repo.ClaudeActivityUtc,
                LastWrite(Path.Combine(repo.GitDir, "logs", "HEAD")),
                LastWrite(Path.Combine(repo.GitDir, "index")),
            }.Max();
            if (time > bestTime)
            {
                bestTime = time;
                best = repo;
            }
        }
        return DateTime.UtcNow - bestTime < ActiveWindow ? best : null;
    }

    static DateTime LastWrite(string path)
    {
        try { return File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue; }
        catch { return DateTime.MinValue; }
    }

    static string? CurrentBranch(Repo repo)
    {
        try
        {
            string head = File.ReadAllText(Path.Combine(repo.GitDir, "HEAD")).Trim();
            return head.StartsWith("ref: refs/heads/") ? head["ref: refs/heads/".Length..] : null;
        }
        catch
        {
            return null;
        }
    }

    void PollActiveRepo()
    {
        if (!PollIncoming || Paused || Interlocked.Exchange(ref _polling, 1) == 1) return;
        try
        {
            var repo = ActiveRepo();
            if (repo == null || CurrentBranch(repo) is not { } branch) return;
            if (_retryAfterUtc.TryGetValue(repo.Root, out var retry) && DateTime.UtcNow < retry) return;

            // Önce sadece bak (hiçbir şey yazmaz); GitHub'daki uç bizdekinden farklıysa o dalı fetch et
            string? output = RunGit(repo.Root, $"ls-remote --heads origin refs/heads/{branch}", 20000);
            if (output == null)
            {
                _retryAfterUtc[repo.Root] = DateTime.UtcNow + RetryAfterFailure;
                return;
            }
            string? remote = output.Split('\t', '\n').FirstOrDefault()?.Trim();
            if (string.IsNullOrEmpty(remote)) return;

            string? local = RunGit(repo.Root, $"rev-parse --verify --quiet refs/remotes/origin/{branch}")?.Trim();
            if (remote == local) return;

            // Fetch reflog'a "fetch" satırı yazar; izleyici bunu yakalayıp "Yeni commit" bildirimi üretir
            RunGit(repo.Root, $"fetch --quiet --no-tags origin {branch}", 60000);
        }
        catch (Exception ex)
        {
            App.Log(ex);
        }
        finally
        {
            Interlocked.Exchange(ref _polling, 0);
        }
    }

    // ---------------------------------------------------------------- yardımcılar

    /// <summary>git'i görünmez çalıştırır; asla şifre/giriş penceresi açmaz. Hata veya zaman aşımında null.</summary>
    static string? RunGit(string repoRoot, string arguments, int timeoutMs = 10000)
    {
        try
        {
            var info = new ProcessStartInfo("git", arguments)
            {
                WorkingDirectory = repoRoot,
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
            };
            info.Environment["GIT_TERMINAL_PROMPT"] = "0";
            info.Environment["GCM_INTERACTIVE"] = "never";
            info.Environment["GIT_ASKPASS"] = "";
            info.Environment["SSH_ASKPASS"] = "";

            using var process = Process.Start(info);
            if (process == null) return null;
            var output = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(timeoutMs))
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                return null;
            }
            return process.ExitCode == 0 ? output.Result : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>"https://github.com/a/b.git" veya "git@github.com:a/b.git" → "https://github.com/a/b".</summary>
    static string? WebUrl(string? remote)
    {
        if (string.IsNullOrWhiteSpace(remote)) return null;
        var ssh = Regex.Match(remote, @"^git@([^:]+):(.+?)(\.git)?$");
        if (ssh.Success) return $"https://{ssh.Groups[1].Value}/{ssh.Groups[2].Value}";
        var https = Regex.Match(remote, @"^https?://(?:[^@/]+@)?([^/]+)/(.+?)(\.git)?/?$");
        return https.Success ? $"https://{https.Groups[1].Value}/{https.Groups[2].Value}" : null;
    }
}
