using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace TopDock.Interop;

/// <summary>
/// Windows'la birlikte gelen winsqlite3.dll üzerinden minimal, salt-okunur SQLite erişimi (NuGet gerekmez).
/// </summary>
internal static class Sqlite
{
    const int SQLITE_OK = 0;
    const int SQLITE_ROW = 100;
    const int SQLITE_OPEN_READONLY = 0x1;

    [DllImport("winsqlite3.dll")]
    static extern int sqlite3_open_v2(byte[] filename, out IntPtr db, int flags, IntPtr vfs);

    [DllImport("winsqlite3.dll")]
    static extern int sqlite3_close(IntPtr db);

    [DllImport("winsqlite3.dll")]
    static extern int sqlite3_busy_timeout(IntPtr db, int milliseconds);

    [DllImport("winsqlite3.dll")]
    static extern int sqlite3_prepare16_v2(IntPtr db, [MarshalAs(UnmanagedType.LPWStr)] string sql, int nByte, out IntPtr stmt, IntPtr tail);

    [DllImport("winsqlite3.dll")]
    static extern int sqlite3_step(IntPtr stmt);

    [DllImport("winsqlite3.dll")]
    static extern int sqlite3_finalize(IntPtr stmt);

    [DllImport("winsqlite3.dll")]
    static extern int sqlite3_column_count(IntPtr stmt);

    [DllImport("winsqlite3.dll")]
    static extern IntPtr sqlite3_column_text16(IntPtr stmt, int column);

    [DllImport("winsqlite3.dll")]
    static extern IntPtr sqlite3_errmsg16(IntPtr db);

    /// <summary>Sorguyu çalıştırır; her satırı metin sütunları olarak döner.</summary>
    public static List<string?[]> Query(string path, string sql)
    {
        var rows = new List<string?[]>();
        if (sqlite3_open_v2(Encoding.UTF8.GetBytes(path + "\0"), out var db, SQLITE_OPEN_READONLY, IntPtr.Zero) != SQLITE_OK)
        {
            if (db != IntPtr.Zero) sqlite3_close(db);
            throw new InvalidOperationException($"SQLite açılamadı: {path}");
        }

        try
        {
            sqlite3_busy_timeout(db, 300);
            if (sqlite3_prepare16_v2(db, sql, -1, out var stmt, IntPtr.Zero) != SQLITE_OK)
                throw new InvalidOperationException(Marshal.PtrToStringUni(sqlite3_errmsg16(db)));

            try
            {
                int columns = sqlite3_column_count(stmt);
                while (sqlite3_step(stmt) == SQLITE_ROW)
                {
                    var row = new string?[columns];
                    for (int i = 0; i < columns; i++)
                        row[i] = Marshal.PtrToStringUni(sqlite3_column_text16(stmt, i));
                    rows.Add(row);
                }
            }
            finally
            {
                sqlite3_finalize(stmt);
            }
        }
        finally
        {
            sqlite3_close(db);
        }
        return rows;
    }
}
