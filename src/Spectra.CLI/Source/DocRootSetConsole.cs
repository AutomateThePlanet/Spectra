using Spectra.Core.Source;

namespace Spectra.CLI.Source;

/// <summary>Spec 106: printing a root set's warnings from commands that have no JSON warnings channel.</summary>
public static class DocRootSetConsole
{
    /// <summary>
    /// Writes each of <see cref="DocRootSet.Warnings"/> (missing or duplicate documentation folders; empty unless
    /// <c>source.local_dirs</c> is used) to stderr as <c>Warning: …</c>, and returns the set.
    /// </summary>
    public static DocRootSet WriteWarnings(this DocRootSet roots)
    {
        foreach (var warning in roots.Warnings)
        {
            Console.Error.WriteLine($"Warning: {warning}");
        }

        return roots;
    }
}
