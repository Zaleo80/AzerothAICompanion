using Xunit;

// Native RichEdit rendering uses process-wide Windows state. Concurrent STA rendering
// caused intermittent access violations before managed assertions could complete.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
