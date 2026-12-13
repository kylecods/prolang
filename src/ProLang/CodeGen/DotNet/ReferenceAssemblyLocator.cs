using System.Diagnostics.CodeAnalysis;

using Mono.Cecil;

namespace ProLang.CodeGen.DotNet
{
    /// <summary>
    /// Finds the .NET reference assemblies the emitter resolves BCL types against, and reads them
    /// with Cecil.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The emitter needs Cecil <see cref="TypeReference"/>s for BCL types, which means reading real
    /// assembly files. The runtime does not expose a single canonical location for these, so this
    /// probes four in order of preference:
    /// </para>
    /// <list type="number">
    ///   <item><description>The shared framework — <c>Program Files\dotnet\shared\Microsoft.NETCore.App\&lt;version&gt;</c>.</description></item>
    ///   <item><description>The SDK reference pack — <c>Program Files\dotnet\packs\Microsoft.NETCore.App.Ref\&lt;version&gt;\ref\&lt;tfm&gt;</c>.</description></item>
    ///   <item><description>A user-local reference pack under <c>~/.dotnet/packs</c>.</description></item>
    ///   <item><description>The directory the compiler itself is running from.</description></item>
    /// </list>
    /// <para>
    /// <b>Cost.</b> Reading this set — <c>System.Private.CoreLib.dll</c> in particular — is the single
    /// most expensive thing the .NET backend does: roughly 9 ms and 7.4 MB per emitter instance,
    /// which measurements put at about 99% of total compile time for small programs. See
    /// <c>docs/perf/baseline-2026-08-15.md</c>. Extracting it here is what makes caching or lazy
    /// loading a contained change rather than surgery on the emitter.
    /// </para>
    /// </remarks>
    internal static class ReferenceAssemblyLocator
    {

        #region Fields

        private static readonly Lock CacheGate = new();

        /// <summary>
        /// Assemblies loaded for every compilation, whether or not the program imports anything.
        /// </summary>
        /// <remarks>
        /// <c>System.Private.CoreLib</c> must come first: it holds the actual definitions of the core
        /// types, while <c>System.Runtime</c> and friends only forward to it. Resolution walks this
        /// list in order and takes the first match, so a forwarding facade appearing first would
        /// yield a type reference with no members on it.
        /// </remarks>
        private static readonly string[] RequiredAssemblies =
        [
            "System.Private.CoreLib.dll",
            "System.Runtime.dll",
            "System.Console.dll",
            "System.Collections.dll",
            "System.Collections.Concurrent.dll",
            "System.Linq.dll",
            "System.Text.RegularExpressions.dll",
            "System.IO.FileSystem.dll",
            "System.Threading.dll",
            "System.Net.Primitives.dll",
            "System.Text.Json.dll",
            "Microsoft.CSharp.dll",
        ];

        private static IReadOnlyList<AssemblyDefinition>? _cachedAssemblies;

        #endregion

        #region Public Methods

        /// <summary>
        /// Reads the required runtime assemblies, skipping any that cannot be found or read.
        /// </summary>
        /// <returns>
        /// The loaded assemblies, deduplicated by simple name and ordered as
        /// <see cref="RequiredAssemblies"/>. Empty if no reference directory could be located.
        /// </returns>
        /// <remarks>
        /// <para>
        /// The result is cached for the lifetime of the process. Reading this set costs roughly 9 ms
        /// and 7.4 MB — measurably around 99% of the time taken to compile a small program — and the
        /// reference assemblies cannot change while the compiler is running, so paying it once is
        /// both safe and a large win for anything that emits more than once: the test suite, the
        /// benchmarks, multi-file builds, and any future watch mode.
        /// </para>
        /// <para>
        /// Sharing <see cref="AssemblyDefinition"/> instances between emitters is safe because they
        /// are only ever read from. <c>ImportReference</c> mutates the *target* module, never the
        /// source definition, and Cecil's own lazy metadata caches are then shared too rather than
        /// being rebuilt per emit. Callers must not dispose what they get back.
        /// </para>
        /// </remarks>
        public static IReadOnlyList<AssemblyDefinition> LoadRuntimeAssemblies()
        {
            if (_cachedAssemblies is not null)
            {
                return _cachedAssemblies;
            }

            lock (CacheGate)
            {
                return _cachedAssemblies ??= ReadRuntimeAssemblies();
            }
        }

        #endregion

        #region Internal Methods

        /// <summary>
        /// Drops the cached assemblies so the next call re-reads them from disk.
        /// </summary>
        /// <remarks>Exists for tests that need to observe the cold-start path.</remarks>
        internal static void ClearCache()
        {
            lock (CacheGate)
            {
                _cachedAssemblies = null;
            }
        }

        /// <summary>
        /// Returns the subdirectory of <paramref name="root"/> with the highest parsed version,
        /// falling back to ordinal directory-name order when names are not version-formatted, or
        /// <see langword="null"/> if there are none.
        /// </summary>
        /// <param name="root">The parent directory whose subdirectories are inspected.</param>
        /// <returns>
        /// The full path of the highest-versioned (or lexicographically greatest) subdirectory, or
        /// <see langword="null"/> when <paramref name="root"/> does not exist or contains no subdirectories.
        /// </returns>
        /// <remarks>
        /// Handles both numeric version directory names (such as <c>11.0.1</c> or <c>11.0.0-rc.1</c>)
        /// and target framework moniker names (such as <c>net11.0</c>), preferring higher numeric
        /// versions and stable releases over prereleases so multi-digit versions like <c>11.0.1</c>
        /// sort above <c>8.0.34</c>.
        /// </remarks>
        internal static string? LatestSubdirectory(string root)
        {
            if (!Directory.Exists(root))
            {
                return null;
            }

            string[] directories = Directory.GetDirectories(root);

            if (directories.Length == 0)
            {
                return null;
            }

            string best = directories[0];

            for (int i = 1; i < directories.Length; i++)
            {
                if (CompareVersionedDirectoryNames(directories[i], best) > 0)
                {
                    best = directories[i];
                }
            }

            return best;
        }

        #endregion

        #region Private Methods

        private static int CompareVersionedDirectoryNames(string leftPath, string rightPath)
        {
            string leftName = Path.GetFileName(leftPath);
            string rightName = Path.GetFileName(rightPath);

            bool leftParsed = TryParseDirectoryVersion(leftName, out Version? leftVersion, out bool leftPrerelease);
            bool rightParsed = TryParseDirectoryVersion(rightName, out Version? rightVersion, out bool rightPrerelease);

            if (leftParsed && rightParsed && leftVersion is not null && rightVersion is not null)
            {
                int versionOrder = leftVersion.CompareTo(rightVersion);

                if (versionOrder != 0)
                {
                    return versionOrder;
                }

                if (leftPrerelease != rightPrerelease)
                {
                    return leftPrerelease ? -1 : 1;
                }

                return string.Compare(leftName, rightName, StringComparison.Ordinal);
            }

            if (leftParsed != rightParsed)
            {
                return leftParsed ? 1 : -1;
            }

            return string.Compare(leftName, rightName, StringComparison.Ordinal);
        }

        /// <summary>
        /// Probes the well-known install layouts for a directory of reference assemblies.
        /// </summary>
        /// <returns>The first directory found, or the compiler's own runtime directory as a fallback.</returns>
        private static string? FindReferenceDirectory() =>
            FindSharedFrameworkDirectory()
            ?? FindReferencePackDirectory(Environment.SpecialFolder.ProgramFiles)
            ?? FindReferencePackDirectory(Environment.SpecialFolder.UserProfile)
            ?? System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory();

        private static string? FindReferencePackDirectory(Environment.SpecialFolder folder)
        {
            // The user-profile layout nests the packs under ".dotnet"; the machine-wide one does not.
            string root = folder == Environment.SpecialFolder.UserProfile
                ? Path.Combine(Environment.GetFolderPath(folder), ".dotnet", "packs", "Microsoft.NETCore.App.Ref")
                : Path.Combine(Environment.GetFolderPath(folder), "dotnet", "packs", "Microsoft.NETCore.App.Ref");

            string? version = LatestSubdirectory(root);

            if (version is null)
            {
                return null;
            }

            // A reference pack holds ref/<tfm>/, e.g. ref/net11.0/.
            return LatestSubdirectory(Path.Combine(version, "ref"));
        }

        private static string? FindSharedFrameworkDirectory()
        {
            string root = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "dotnet", "shared", "Microsoft.NETCore.App");

            return LatestSubdirectory(root);
        }

        private static List<AssemblyDefinition> ReadRuntimeAssemblies()
        {
            List<AssemblyDefinition> assemblies = new List<AssemblyDefinition>(RequiredAssemblies.Length);
            string? directory = FindReferenceDirectory();

            if (directory is null || !Directory.Exists(directory))
            {
                return assemblies;
            }

            HashSet<string> loadedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string fileName in RequiredAssemblies)
            {
                string path = Path.Combine(directory, fileName);

                if (!File.Exists(path))
                {
                    continue;
                }

                try
                {
                    AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(path, new ReaderParameters { ReadSymbols = false });

                    if (loadedNames.Add(assembly.Name.Name))
                    {
                        assemblies.Add(assembly);
                    }
                }
                catch (Exception)
                {
                    // A reference assembly we cannot read is not fatal — resolution will report a
                    // diagnostic for any type that turns out to be missing as a result.
                }
            }

            return assemblies;
        }

        private static bool TryParseDirectoryVersion(
            string directoryName,
            [NotNullWhen(true)] out Version? version,
            out bool isPrerelease)
        {
            ReadOnlySpan<char> span = directoryName.AsSpan();

            if (span.StartsWith("net", StringComparison.OrdinalIgnoreCase)
                && span.Length > 3
                && char.IsAsciiDigit(span[3]))
            {
                span = span[3..];
            }

            int dashIndex = span.IndexOf('-');
            isPrerelease = dashIndex >= 0;
            ReadOnlySpan<char> versionPart = isPrerelease ? span[..dashIndex] : span;

            return Version.TryParse(versionPart, out version);
        }

        #endregion

    }
}
