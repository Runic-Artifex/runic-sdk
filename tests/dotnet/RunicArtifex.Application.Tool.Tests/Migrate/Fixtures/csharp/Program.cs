using Microsoft.Extensions.DependencyInjection;
using Runic.Application.Views;
using Runic.Application.Views.Desktop;
using static Runic.Desktop.DesktopMenuItem;
using Desktop = Runic.Desktop;
using Runic.MyCompany.Tools;
using Acme.Runic.Helpers;

#pragma warning disable RUNICBRIDGE017, RUNICDESK001 // renamed in 0.25
[assembly: System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "RAV1003:View naming")]

var services = new ServiceCollection().AddRunicViews().AddRunicPlatformServices();
var options = new RunicDesktopHostOptions { MenuBar = [] };
global::Runic.Application.Views.RunicWindowOptions window = new() { StartPage = "index.html" };
Runic.Desktop.DesktopHostOptions qualified = new();
var locale = System.Environment.GetEnvironmentVariable("RUNIC_LOCALE");
var helper = new RunicHelper();
var log = "Runic.Desktop";
var frame = new System.Uri("http://127.0.0.1/_runic_frame/token").AbsolutePath.StartsWith("/_runic_frame/", System.StringComparison.Ordinal);
var running = System.Diagnostics.Process.GetProcessesByName("dotnet-runic");
var pattern = new System.Text.RegularExpressions.Regex("Runic(Window|View)");
const string Banner = "RUNIC.DESKTOP"; // a user constant in upper case
System.Console.WriteLine($"{options} {window} {qualified} {locale} {helper} {log} {running} {pattern} {Banner} {frame}");
#pragma warning restore RUNICBRIDGE017

namespace Runic.MyCompany.Tools
{
    /// <summary>Not a Runic name: a user type that merely starts with the old prefix.</summary>
    public sealed class RunicHelper;
}

[RunicUnion]
public abstract partial record Shape;

[RunicUnionAttribute]
public abstract partial record Other;

public sealed partial class Workspace : RunicWindow<WorkspaceViewModel>;
public sealed partial class Welcome : ReactiveRunicView<WelcomeViewModel>;
public interface IShell : IRunicWindowHost;
