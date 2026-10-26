using System.Windows.Media;
using TopDock.Services;

namespace TopDock.Models;

public sealed class DockItemView
{
    public DockItemView(DockItem model)
    {
        Model = model;
        Icon = IconService.GetIcon(model.Path);
    }

    public DockItem Model { get; }
    public string Name => Model.Name;
    public ImageSource? Icon { get; }
}
