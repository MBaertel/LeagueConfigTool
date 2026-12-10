using System.Runtime.Versioning;

[assembly: SupportedOSPlatform("windows")]
// Tests change CultureInfo.CurrentCulture and share no state, but keep them simple and sequential.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
