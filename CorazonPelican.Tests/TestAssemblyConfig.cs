using Xunit;

// Evita contención de CPU/GC entre pruebas HTTP paralelas y el benchmark estricto R-05 (< 2 ms) de CuerpoNoBloqueaTests.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
