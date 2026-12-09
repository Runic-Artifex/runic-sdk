using Microsoft.Extensions.DependencyInjection;
using RunicArtifex.Application.Views;
using RunicArtifex.Application.Views.Desktop;
using static RunicArtifex.Desktop.DesktopMenuItem;
using Desktop = RunicArtifex.Desktop;
using Runic.MyCompany.Tools;
using Acme.Runic.Helpers;

#pragma warning disable RAXBRIDGE017, RAXDESK001 // renamed in 0.25
[assembly: System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "RAXVIEWS1003:View naming")]

var services = new ServiceCollection().AddRaxViews().AddRaxPlatformServices();
var options = new RaxDesktopHostOptions { MenuBar = [] };
global::RunicArtifex.Application.Views.RaxWindowOptions window = new() { StartPage = "index.html" };
RunicArtifex.Desktop.DesktopHostOptions qualified = new();
var locale = System.Environment.GetEnvironmentVariable("RUNIC_LOCALE");
var helper = new RunicHelper();
var log = "RunicArtifex.Desktop";
var frame = new System.Uri("http://127.0.0.1/_rax_frame/token").AbsolutePath.StartsWith("/_rax_frame/", System.StringComparison.Ordinal);
var running = System.Diagnostics.Process.GetProcessesByName("dotnet-runic");
var pattern = new System.Text.RegularExpressions.Regex("Runic(Window|View)");
const string Banner = "RUNIC.DESKTOP"; // a user constant in upper case
System.Console.WriteLine($"{options} {window} {qualified} {locale} {helper} {log} {running} {pattern} {Banner} {frame}");
#pragma warning restore RAXBRIDGE017

namespace Runic.MyCompany.Tools
{
    /// <summary>Not a Runic name: a user type that merely starts with the old prefix.</summary>
    public sealed class RunicHelper;
}

[RaxUnion]
public abstract partial record Shape;

[RaxUnionAttribute]
public abstract partial record Other;

public sealed partial class Workspace : RaxWindow<WorkspaceViewModel>;
public sealed partial class Welcome : ReactiveRaxView<WelcomeViewModel>;
public interface IShell : IRaxWindowHost;
