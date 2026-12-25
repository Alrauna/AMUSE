using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Alrauna.Amuse.Editor")]
[assembly: InternalsVisibleTo("Alrauna.Amuse.Tests.Editor")]

// The first-party Census collector and tests read capture evidence directly.
[assembly: InternalsVisibleTo("Alrauna.Amuse.Research.Editor")]
[assembly: InternalsVisibleTo("Alrauna.Amuse.Research.Build")]
[assembly: InternalsVisibleTo("Alrauna.Amuse.Research.Tests.Editor")]
