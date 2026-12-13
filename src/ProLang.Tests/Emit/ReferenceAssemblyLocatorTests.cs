using ProLang.CodeGen.DotNet;
using ProLang.Tests.Infrastructure;

namespace ProLang.Tests.Emit
{
    /// <summary>
    /// Verifies version-aware subdirectory selection in <see cref="ReferenceAssemblyLocator"/>.
    /// </summary>
    public sealed class ReferenceAssemblyLocatorTests
    {

        #region Public Methods

        [Fact]
        public void LatestSubdirectory_FallsBackToOrdinalOrderForNonVersionNames()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("ref-locator-fallback");

            Directory.CreateDirectory(scratch.File("alpha"));
            Directory.CreateDirectory(scratch.File("beta"));

            string? selected = ReferenceAssemblyLocator.LatestSubdirectory(scratch.Path);

            Assert.Equal(scratch.File("beta"), selected);
        }

        [Fact]
        public void LatestSubdirectory_PrefersHigherNumericVersionOverLexicographicOrder()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("ref-locator-numeric");

            Directory.CreateDirectory(scratch.File("8.0.34"));
            Directory.CreateDirectory(scratch.File("10.0.16"));
            Directory.CreateDirectory(scratch.File("11.0.1"));

            string? selected = ReferenceAssemblyLocator.LatestSubdirectory(scratch.Path);

            Assert.Equal(scratch.File("11.0.1"), selected);
        }

        [Fact]
        public void LatestSubdirectory_PrefersHigherTfmVersionOverLexicographicOrder()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("ref-locator-tfm");

            Directory.CreateDirectory(scratch.File("net8.0"));
            Directory.CreateDirectory(scratch.File("net10.0"));
            Directory.CreateDirectory(scratch.File("net11.0"));

            string? selected = ReferenceAssemblyLocator.LatestSubdirectory(scratch.Path);

            Assert.Equal(scratch.File("net11.0"), selected);
        }

        [Fact]
        public void LatestSubdirectory_PrefersStableReleaseOverPrerelease()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("ref-locator-prerelease");

            Directory.CreateDirectory(scratch.File("11.0.0-preview.2"));
            Directory.CreateDirectory(scratch.File("11.0.0-rc.1"));
            Directory.CreateDirectory(scratch.File("11.0.0"));

            string? selected = ReferenceAssemblyLocator.LatestSubdirectory(scratch.Path);

            Assert.Equal(scratch.File("11.0.0"), selected);
        }

        [Fact]
        public void LatestSubdirectory_ReturnsNullWhenRootIsMissingOrEmpty()
        {
            using ScratchDirectory scratch = ScratchDirectory.Create("ref-locator-empty");

            string? emptyResult = ReferenceAssemblyLocator.LatestSubdirectory(scratch.Path);
            string? missingResult = ReferenceAssemblyLocator.LatestSubdirectory(scratch.File("does-not-exist"));

            Assert.Null(emptyResult);
            Assert.Null(missingResult);
        }

        #endregion

    }
}
