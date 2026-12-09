using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Diagnosers;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Running;
using BenchmarkDotNet.Toolchains.InProcess.Emit;

// Runs in-process so the benchmark uses this checkout's locked SDK and
// package cache without generating and restoring a second project.
// Usage: dotnet run -c Release --project tests/benchmarks/RunicArtifex.Application.Views.Benchmarks -- --filter '*'
// Rates (frames per second, thread-pool threads): ... -- probe
if (args is ["probe"])
{
    RunicArtifex.Application.Views.Benchmarks.Probe.Run();
    return;
}
// The first Bridge of each fixture ViewModel type, in this fresh process: ... -- bridge-creation. By name: the
// generator's bootstrap pass compiles this file without the generated Bridges that BridgeCreation creates.
if (args is ["bridge-creation"])
{
    typeof(Program).Assembly.GetType("RunicArtifex.Application.Views.Benchmarks.BridgeCreation", throwOnError: true)!
        .GetMethod("RunCold")!.Invoke(null, null);
    return;
}
var config = DefaultConfig.Instance
    .AddJob(Job.Default.WithToolchain(InProcessEmitToolchain.Instance))
    .AddDiagnoser(MemoryDiagnoser.Default);
BenchmarkSwitcher.FromAssembly(typeof(RunicArtifex.Application.Views.Benchmarks.SnapshotBenchmarks).Assembly).Run(args, config);
