using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Proteus.Tests")]
[assembly: InternalsVisibleTo("Proteus.Refit")]
// Sorcha Refit hosts the body refit IPC alone (SorchaRefit/RefitPlugin.cs).
[assembly: InternalsVisibleTo("SorchaRefit")]
