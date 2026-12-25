using System.Diagnostics;
using SharpExplorer.Core.Listing;
using SharpExplorer.Core.Model;

Console.WriteLine("SharpExplorer Release Performance Benchmark (net10.0)");
Console.WriteLine("=====================================================");

const int count = 100_000;
var catalog = new FolderCatalog(count);
var sw = Stopwatch.StartNew();

long allocBeforeLoad = GC.GetAllocatedBytesForCurrentThread();
for (int i = 0; i < count; i++)
{
    var flags = (i % 20 == 0) ? EntryFlags.Directory : EntryFlags.None;
    catalog.Add($"ProjectReport_{i}_Release_Build.pdf", flags, i * 512L, i * 1000L, i * 1000L);
}
long loadMs = sw.ElapsedMilliseconds;
long loadAllocKb = (GC.GetAllocatedBytesForCurrentThread() - allocBeforeLoad) / 1024;
Console.WriteLine($"Load {count:N0} entries (Arena + Intern + NameKeys): {loadMs} ms ({loadAllocKb:N0} KB alloc)");

var spec = new SortSpec();
sw.Restart();
long allocBeforeSort = GC.GetAllocatedBytesForCurrentThread();
catalog.Sort(spec);
long sortMs = sw.ElapsedMilliseconds;
long sortAlloc = GC.GetAllocatedBytesForCurrentThread() - allocBeforeSort;
Console.WriteLine($"Natural Sort {count:N0} entries (NameKeys): {sortMs} ms ({sortAlloc} B alloc)");

// Second warmup sort + filter steady state
var filter = new FilterOptions { Query = "Report_42" };
catalog.ApplyFilter(filter, recompile: true);
sw.Restart();
long allocBeforeFilter = GC.GetAllocatedBytesForCurrentThread();
catalog.ApplyFilter(filter, recompile: false);
long filterMs = sw.ElapsedMilliseconds;
long filterAlloc = GC.GetAllocatedBytesForCurrentThread() - allocBeforeFilter;
Console.WriteLine($"Filter {count:N0} entries (steady-state): {filterMs} ms, {catalog.VisibleCount:N0} matches ({filterAlloc} B alloc)");

// Extension filter
var extFilter = new FilterOptions { Query = "ext:pdf" };
catalog.ApplyFilter(extFilter, recompile: true);
sw.Restart();
long allocBeforeExt = GC.GetAllocatedBytesForCurrentThread();
catalog.ApplyFilter(extFilter, recompile: false);
long extMs = sw.ElapsedMilliseconds;
long extAlloc = GC.GetAllocatedBytesForCurrentThread() - allocBeforeExt;
Console.WriteLine($"Filter ext:pdf {count:N0} entries: {extMs} ms, {catalog.VisibleCount:N0} matches ({extAlloc} B alloc)");

Console.WriteLine($"Process Working Set: {Process.GetCurrentProcess().WorkingSet64 / (1024 * 1024.0):F1} MB");
