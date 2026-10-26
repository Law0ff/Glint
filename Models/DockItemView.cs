using System.Windows.Media;
using Glint.Services;

namespace Glint.Models;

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
