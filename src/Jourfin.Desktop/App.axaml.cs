using Avalonia;
using Avalonia.Markup.Xaml;
namespace Jourfin.Desktop;

public partial class App : Avalonia.Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);
}
