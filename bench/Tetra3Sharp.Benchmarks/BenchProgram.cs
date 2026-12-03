using BenchmarkDotNet.Running;

namespace Tetra3Sharp.Benchmarks;

internal static class BenchProgram
{
    // "--pipeline ..." runs the end-to-end per-frame timer (PipelineTimer); anything else is BenchmarkDotNet.
    private static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--pipeline") return PipelineTimer.Run(args[1..]);
        BenchmarkSwitcher.FromAssembly(typeof(BenchProgram).Assembly).Run(args);
        return 0;
    }
}
