using System.Reflection;

namespace ProLang.Compiler
{
    /// <summary>
    /// Exposes the ProLang C runtime headers (embedded resources from the native/ folder)
    /// so the C/PSP emitters can write them out next to the generated program.
    /// The runtime is split into modular headers: base.h, prl_types.h, prl_array.h,
    /// prl_string.h, prl_io.h, prl_console.h, prl_psp.h, prolang_runtime.h.
    /// </summary>
    internal static class CRuntimeHeader
    {

        #region Fields

        private const string ResourcePrefix = "ProLang.native.";

        private static readonly string[] RuntimeFiles =
        [
            "base.h",
            "arena.h",
            "strings.h",
            "vector.h",
            "prl_memory.h",
            "prl_types.h",
            "prl_array.h",
            "prl_string.h",
            "prl_io.h",
            "prl_console.h",
            "prl_psp.h",
            "prl_test.h",
            "prolang_runtime.h",
        ];

        #endregion

        #region Properties

        public static string Content => Load("prolang_runtime.h");

        #endregion

        #region Public Methods

        /// <summary>
        /// Writes every runtime header into <paramref name="outputDir"/> so the generated
        /// program can #include "prolang_runtime.h" and build standalone.
        /// </summary>
        public static void WriteAll(string outputDir)
        {
            Directory.CreateDirectory(outputDir);
            foreach (string file in RuntimeFiles)
            {
                File.WriteAllText(Path.Combine(outputDir, file), Load(file));
            }
        }

        #endregion

        #region Private Methods

        private static string Load(string fileName)
        {
            string name = ResourcePrefix + fileName;
            Assembly assembly = Assembly.GetExecutingAssembly();
            using Stream stream = assembly.GetManifestResourceStream(name)
                ?? throw new InvalidOperationException($"Missing embedded runtime resource: {name}");
            using StreamReader reader = new StreamReader(stream);

            return reader.ReadToEnd();
        }

        #endregion

    }
}
