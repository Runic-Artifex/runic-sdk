using System.Reflection;
using RunicArtifex.Application.Views.Generated;
using TUnit.Core;

namespace RunicArtifex.Application.Testing.Tests;

// S4 of #1109: each generated Bridge describes its members as a table, which the assembly's generated
// RaxBridgeTable reads once per ViewModel type (RaxShared.Tables.Bridge.g.cs).
internal sealed class BridgeTableTests
{
    // Every generated Bridge of this test assembly: reading its Table runs the reader on its records.
    private static IEnumerable<(Type Bridge, object Table)> Tables() =>
        typeof(BridgeTableTests).Assembly.GetTypes()
            .Where(type => type.Namespace == "RunicArtifex.Application.Views.Generated.Bridges" && typeof(ViewModelBridge).IsAssignableFrom(type))
            .Select(type => (type, type.GetField("Table", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!));

    private static CommandDescriptor[] Commands(object table) =>
        (CommandDescriptor[])table.GetType().GetProperty("Commands", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(table)!;

    [Test]
    public void EveryGeneratedTableReads()
    {
        var tables = Tables().ToArray();
        Require(tables.Length > 100, $"Only {tables.Length} generated Bridges were found.");
        foreach (var (bridge, table) in tables)
            Require(table.GetType().Name == "RaxBridgeTable", $"{bridge.Name} has no descriptor table.");
    }

    // The first window's Bridge reads its table before the page is served, and S1 keeps ICU off that path (#1159): the
    // reader must not touch System.Globalization, where even CultureInfo.InvariantCulture or
    // NumberFormatInfo.InvariantInfo loads ICU. native-server.yml measures it on a NativeAOT publish; this check runs
    // with every generator change.
    [Test]
    public void TheTableReaderLeavesGlobalizationAlone()
    {
        var configuration = typeof(BridgeTableTests).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration ?? "Debug";
        var reader = Path.Combine(FindWorkspaceRoot(), "tests", "dotnet", "RunicArtifex.Application.Testing.Tests", "obj", configuration,
            "net10.0", "rax-bridge", "RaxShared.Tables.Bridge.g.cs");
        var source = string.Join('\n', File.ReadAllLines(reader).Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));
        foreach (var culture in new[] { "Globalization", "Culture", "int.Parse", "IFormatProvider" })
            Require(!source.Contains(culture, StringComparison.Ordinal), $"{reader} uses {culture}, which loads ICU on the startup path.");
    }

    // A stream command's ExecuteStreamAsync and an async key resolver's ResolveArgumentAsync were async lambdas, and the
    // runtime calls them without awaiting first (BridgeRuntime.Operations): an exception, even one before their first
    // await, must stay the returned task's. Their arms are in async switch methods, so it does. A ViewModel of another
    // type makes the arm's cast throw before anything else runs.
    [Test]
    public async Task StreamCommandsAndAsyncKeyResolversFailThroughTheirTaskAsync()
    {
        var streams = 0;
        var resolvers = 0;
        foreach (var (bridge, table) in Tables())
        {
            foreach (var command in Commands(table))
            {
                if (command.ExecuteStreamAsync is { } executeStream)
                {
                    streams++;
                    var task = executeStream(new object(), new BridgeOperationExecution(command.CreateStream!()), CancellationToken.None, null);
                    await RequireFaultedAsync(task, $"{bridge.Name}.{command.Name} ExecuteStreamAsync").ConfigureAwait(false);
                }
                if (command.ResolveArgumentAsync is { } resolve)
                {
                    resolvers++;
                    var task = resolve(new object(), null, CancellationToken.None).AsTask();
                    await RequireFaultedAsync(task, $"{bridge.Name}.{command.Name} ResolveArgumentAsync").ConfigureAwait(false);
                }
            }
        }
        Require(streams > 0 && resolvers > 0, $"The fixtures have {streams} stream commands and {resolvers} async key resolvers.");
    }

    private static async Task RequireFaultedAsync(Task task, string member)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (InvalidCastException)
        {
            return;
        }
        throw new InvalidOperationException($"{member} did not fail with its ViewModel's cast.");
    }

    private static string FindWorkspaceRoot()
    {
        for (var directory = new DirectoryInfo(Environment.CurrentDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "RunicArtifexSdk.Core.slnx"))) return directory.FullName;
        throw new InvalidOperationException("Could not locate the Runic SDK workspace root.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
