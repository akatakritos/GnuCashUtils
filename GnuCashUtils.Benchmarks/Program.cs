using BenchmarkDotNet.Running;
using GnuCashUtils.Benchmarks;

// Run in Release:  dotnet run -c Release --project GnuCashUtils.Benchmarks -- --filter '*'
// Set GNUCASH_BENCH_DB to point at a different gnucash sqlite file.
BenchmarkSwitcher.FromAssembly(typeof(ClassifierBenchmarks).Assembly).Run(args);
