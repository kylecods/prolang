using ProLang.Portable;

namespace ProLang.Psp
{
    internal static class Code
    {

        #region Fields

        internal static int Bytes;

        private const int MethodLimit = 65536;
        private const int ValueBytes = 8;

        [PspStorage(MethodLimit * 4, 16)]
        private static uint methodSlots;

        #endregion

        #region Internal Methods

        [PspExport("pvm_array_element")]
        internal static uint ArrayElement(int handle, int index)
        {
            int valid = Objects.ValidateArray(handle, index);

            return Native.Address(ref Heap.HandleTable[valid].Values[index]);
        }

        [PspExport("Host_Call")]
        internal static void Call(int mid, int frame, uint result)
        {
            if ((uint)mid >= MethodLimit)
            {
                Platform.Fail("invalid JIT call");
            }

            uint code = Native.Read32(Native.Address(ref methodSlots) + (uint)mid * 4);
            if (code == 0 || (uint)frame >= Limits.ValueStackSlots || (uint)frame >= (uint)Interpreter.Memory.Length)
            {
                Platform.Fail("invalid JIT call");
            }

            Native.Invoke(code, Native.Address(Interpreter.Memory) + (uint)frame * ValueBytes, result);
        }

        [PspExport("Host_Counter")]
        internal static uint Counter() => Native.Address(ref Interpreter.Steps);

        [PspExport("pvm_enter")]
        internal static void Enter(int mid, uint frame) => Interpreter.Enter(mid, FrameIndex(frame));

        [PspExport("pvm_field_element")]
        internal static uint FieldElement(int handle, int field)
        {
            int slot = Objects.ValidateField(handle, field);

            return Native.Address(ref Heap.HandleTable[handle].Values[slot]);
        }

        [PspExport("Host_GlobalSlot")]
        internal static uint GlobalSlot(int index)
        {
            if (index < Limits.ValueStackSlots || index >= Interpreter.Memory.Length)
            {
                Platform.Fail("invalid global slot");
            }

            return Native.Address(ref Interpreter.Memory[index]);
        }

        [PspExport("Host_Helper")]
        internal static uint Helper(int number)
        {
            if (number == JitAbi.HelperEnter)
            {
                return Native.Enter();
            }

            if (number == JitAbi.HelperLeave)
            {
                return Native.Leave();
            }

            if (number == JitAbi.HelperSlow)
            {
                return Native.Slow();
            }

            if (number == JitAbi.HelperArrayElement)
            {
                return Native.ArrayElement();
            }

            if (number == JitAbi.HelperFieldElement)
            {
                return Native.FieldElement();
            }

            if (number == JitAbi.HelperArrayLength)
            {
                return Native.ArrayLength();
            }

            return Native.Trap();
        }

        [PspExport("pvm_leave")]
        internal static void Leave(int mid, uint frame) => Interpreter.Leave(mid, FrameIndex(frame));

        [PspExport("Host_MethodSlot")]
        internal static uint MethodSlot(int method)
        {
            if ((uint)method >= MethodLimit)
            {
                Platform.Fail("method index out of bounds");
            }

            return Native.Address(ref methodSlots) + (uint)method * 4;
        }

        [PspExport("pvm_code_ready")]
        internal static void Ready(int mid, int offset, uint[] words, int count, byte[] image)
        {
            if ((uint)mid >= MethodLimit || count < 0 || count > words.Length || offset < 0 || offset >= image.Length)
            {
                Platform.Fail("invalid generated code");
            }

            if (count > int.MaxValue / 4)
            {
                Platform.Fail("generated code too large");
            }

            int bytes = count * 4;
            uint code = PspSdk.Memalign(64, (uint)bytes);
            if (code == 0)
            {
                Platform.Fail("code allocation failed");
            }

            PspSdk.Copy(code, Native.Address(words), (uint)bytes);
            Native.Write32(MethodSlot(mid), code);
            PspSdk.WriteBack(code, bytes);
            PspSdk.InvalidateInstructions(code, bytes);
            Bytes += bytes;
            uint name = Native.Address(image) + (uint)offset;
            if (PspSdk.Find(name, 0, (uint)(image.Length - offset)) == 0)
            {
                Platform.Fail("invalid method name");
            }

            if (Platform.Log != 0)
            {
                PspSdk.PrintMethod(Platform.Log, "METHOD %d %s code_bytes=%d\n", mid, name, bytes);
            }

            uint file = Platform.TestFrames == 0 ? 0 : PspSdk.Open("jit-mips.bin", mid == 0 ? "wb" : "ab");
            if (file != 0)
            {
                PspSdk.Write(code, 1, bytes, file);
                PspSdk.Close(file);
            }
        }

        [PspExport("Host_Reset")]
        internal static void Reset()
        {
            Arrays.Reset();
            uint slots = Native.Address(ref methodSlots);
            for (int i = 0; i < MethodLimit; i++)
            {
                uint entry = slots + (uint)i * 4;
                uint code = Native.Read32(entry);
                if (code != 0)
                {
                    PspSdk.Free(code);
                }

                Native.Write32(entry, 0);
            }

            Bytes = 0;
        }

        [PspExport("pvm_slow")]
        internal static int Slow(int mid, int pc, uint frame) => Interpreter.Slow(mid, pc, FrameIndex(frame));

        [PspExport("pvm_trap")]
        internal static void Trap(int reason)
        {
            Platform.Fail(reason switch
            {
                JitAbi.TrapExpectedInt32 => "expected an int32 value",
                JitAbi.TrapExpectedArray => "expected non-null array",
                JitAbi.TrapBudget => "instruction budget exceeded",
                JitAbi.TrapIndexOutOfRange => "array index out of bounds",
                JitAbi.TrapDivideByZero => "division by zero",
                JitAbi.TrapDivisionOverflow => "int32 division overflow",
                _ => "JIT value kind check failed"
            });
        }

        #endregion

        #region Private Methods

        [PspInline]
        private static int FrameIndex(uint address)
        {
            uint start = Native.Address(Interpreter.Memory);
            uint displacement = address - start;
            int length = Interpreter.Memory.Length;
            if (length > Limits.ValueStackSlots)
            {
                length = Limits.ValueStackSlots;
            }

            if (address < start || displacement >= (uint)length * ValueBytes || (displacement & (ValueBytes - 1)) != 0)
            {
                Platform.Fail("invalid JIT frame");
            }

            return (int)(displacement / ValueBytes);
        }

        #endregion

    }
}

