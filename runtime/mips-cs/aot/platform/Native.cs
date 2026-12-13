using ProLang.Portable;

[assembly: ProLang.Psp.PspModule("ProLang MSIL", 0, 0, 1, 0x80004000, 512, 12 * 1024)]

namespace ProLang.Psp
{
    [AttributeUsage(AttributeTargets.Assembly)]
    internal sealed class PspModuleAttribute(string name, int attributes, int major, int minor,
        uint threadAttributes, int stackKb, int heapKb) : Attribute
    {

        #region Properties

        public object[] Settings { get; } = [name, attributes, major, minor, threadAttributes, stackKb, heapKb];

        #endregion

    }

    [AttributeUsage(AttributeTargets.Method)]
    internal sealed class PspImportAttribute(string symbol) : Attribute
    {

        #region Properties

        public string Symbol { get; } = symbol;

        #endregion

    }

    [AttributeUsage(AttributeTargets.Method | AttributeTargets.Field)]
    internal sealed class PspExportAttribute(string symbol) : Attribute
    {

        #region Properties

        public string Symbol { get; } = symbol;

        #endregion

    }

    [AttributeUsage(AttributeTargets.Field)]
    internal sealed class PspStorageAttribute(int bytes, int alignment, string? hex = null) : Attribute
    {

        #region Properties

        public int Alignment { get; } = alignment;

        public int Bytes { get; } = bytes;

        public string? Hex { get; } = hex;

        #endregion

    }

    [AttributeUsage(AttributeTargets.Method)]
    internal sealed class PspIntrinsicAttribute(string operation, string? symbol = null) : Attribute
    {

        #region Properties

        public string Operation { get; } = operation;

        public string? Symbol { get; } = symbol;

        #endregion

    }

    [AttributeUsage(AttributeTargets.Method)]
    internal sealed class PspInlineAttribute : Attribute
    {
    }

    /// <summary>Raw Allegrex addresses and little-endian scalar memory operations.</summary>
    internal static class Native
    {

        #region Internal Methods

        [PspIntrinsic("identity")]
        internal static uint Address(string value) => throw new PlatformNotSupportedException();

        [PspIntrinsic("identity")]
        internal static uint Address(byte[] value) => throw new PlatformNotSupportedException();

        [PspIntrinsic("identity")]
        internal static uint Address(uint[] value) => throw new PlatformNotSupportedException();

        [PspIntrinsic("identity")]
        internal static uint Address(Value[] value) => throw new PlatformNotSupportedException();

        [PspIntrinsic("identity")]
        internal static uint Address(ref Value value) => throw new PlatformNotSupportedException();

        [PspIntrinsic("identity")]
        internal static uint Address(ref int value) => throw new PlatformNotSupportedException();

        [PspIntrinsic("identity")]
        internal static uint Address(ref uint value) => throw new PlatformNotSupportedException();

        [PspIntrinsic("symbol", "pvm_array_element")]
        internal static uint ArrayElement() => throw new PlatformNotSupportedException();

        [PspIntrinsic("symbol", "Objects_ArrayLength")]
        internal static uint ArrayLength() => throw new PlatformNotSupportedException();

        [PspIntrinsic("identity")]
        internal static byte[] AsBytes(uint address) => throw new PlatformNotSupportedException();

        [PspIntrinsic("symbol", "Platform_CallbackThread")]
        internal static uint CallbackThread() => throw new PlatformNotSupportedException();

        [PspIntrinsic("symbol", "pvm_enter")]
        internal static uint Enter() => throw new PlatformNotSupportedException();

        [PspIntrinsic("symbol", "Platform_ExitCallback")]
        internal static uint ExitCallback() => throw new PlatformNotSupportedException();

        [PspIntrinsic("symbol", "pvm_field_element")]
        internal static uint FieldElement() => throw new PlatformNotSupportedException();

        [PspIntrinsic("call2")]
        internal static void Invoke(uint address, uint first, uint second) => throw new PlatformNotSupportedException();

        [PspIntrinsic("symbol", "pvm_leave")]
        internal static uint Leave() => throw new PlatformNotSupportedException();

        [PspIntrinsic("load16")]
        internal static uint Read16(uint address) => throw new PlatformNotSupportedException();

        [PspIntrinsic("load32")]
        internal static uint Read32(uint address) => throw new PlatformNotSupportedException();

        [PspIntrinsic("load8")]
        internal static uint Read8(uint address) => throw new PlatformNotSupportedException();

        [PspIntrinsic("symbol", "pvm_slow")]
        internal static uint Slow() => throw new PlatformNotSupportedException();

        [PspIntrinsic("symbol", "pvm_trap")]
        internal static uint Trap() => throw new PlatformNotSupportedException();

        [PspIntrinsic("store16")]
        internal static void Write16(uint address, uint value) => throw new PlatformNotSupportedException();

        [PspIntrinsic("store32")]
        internal static void Write32(uint address, uint value) => throw new PlatformNotSupportedException();

        [PspIntrinsic("store8")]
        internal static void Write8(uint address, uint value) => throw new PlatformNotSupportedException();

        [PspIntrinsic("storeFloat")]
        internal static void WriteFloat(uint address, int value) => throw new PlatformNotSupportedException();

        #endregion

    }
}

