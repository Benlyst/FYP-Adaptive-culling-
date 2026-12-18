using System.Runtime.CompilerServices;

// The editor tooling wires scene components through internal configuration methods,
// and the EditMode tests exercise internal helpers directly.
[assembly: InternalsVisibleTo("AdaptiveCulling.Editor")]
[assembly: InternalsVisibleTo("AdaptiveCulling.Tests.EditMode")]
