using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;

using ProLang.Tests.Infrastructure;

namespace ProLang.Tests.Compiler
{
    public sealed class X64DisassemblerTests
    {

        #region Public Methods

        [Fact]
        public void CoreX64Instructions_AllFamilies_RoundTripThroughDisassemblerAndValidator()
        {
            const string source = """
                import "io"
                import "collections/bytebuf"
                import "collections/list"
                import "x64"

                func main()
                {
                    let buf: ByteBuffer = ByteBuffer->new()
                    x64_nop(buf)
                    x64_push(buf, X64Reg.RBP)
                    x64_push(buf, X64Reg.R12)
                    x64_mov_rr(buf, X64Reg.RBP, X64Reg.RSP)
                    x64_sub_ri32(buf, X64Reg.RSP, 64)
                    x64_mov_ri32(buf, X64Reg.RAX, -42)
                    let hi64: uint64 = 0x12345678
                    let lo_hi: uint64 = 0x9ABC
                    let lo_lo: uint64 = 0xDEF0
                    let s16: uint64 = 65536
                    let imm64: uint64 = (hi64 * s16 * s16) + (lo_hi * s16) + lo_lo
                    x64_mov_ri64(buf, X64Reg.R8, imm64)
                    x64_mov_mr64(buf, X64Reg.RBP, -8, X64Reg.RCX)
                    x64_mov_rm64(buf, X64Reg.RDX, X64Reg.RBP, -8)
                    x64_mov_mr32(buf, X64Reg.RBP, -16, X64Reg.R9)
                    x64_mov_rm32(buf, X64Reg.R10, X64Reg.RBP, -16)
                    x64_mov_mr16(buf, X64Reg.RSP, 32, X64Reg.RAX)
                    x64_mov_mr8(buf, X64Reg.R8, 0, X64Reg.RDX)
                    x64_movzx_rm8(buf, X64Reg.RAX, X64Reg.RBP, -20)
                    x64_movzx_rm16(buf, X64Reg.RCX, X64Reg.RBP, -24)
                    x64_movsx_rr8(buf, X64Reg.RAX, X64Reg.RAX)
                    x64_movsx_rr16(buf, X64Reg.RAX, X64Reg.RAX)
                    x64_movsxd_rr(buf, X64Reg.RAX, X64Reg.RCX)
                    x64_lea_disp(buf, X64Reg.R9, X64Reg.RBP, -24)
                    x64_lea_rip(buf, X64Reg.RCX, 0x100)
                    x64_add_rr(buf, X64Reg.RAX, X64Reg.RCX)
                    x64_add_ri32(buf, X64Reg.RAX, 128)
                    x64_sub_rr(buf, X64Reg.RAX, X64Reg.RDX)
                    x64_imul_rr(buf, X64Reg.RAX, X64Reg.R8)
                    x64_cqo(buf)
                    x64_idiv64(buf, X64Reg.R10)
                    x64_neg64(buf, X64Reg.RAX)
                    x64_not64(buf, X64Reg.RCX)
                    x64_and_rr(buf, X64Reg.RAX, X64Reg.RCX)
                    x64_and_ri32(buf, X64Reg.R8, 1)
                    x64_or_rr(buf, X64Reg.RAX, X64Reg.RDX)
                    x64_xor_rr(buf, X64Reg.RAX, X64Reg.RAX)
                    x64_shl_cl(buf, X64Reg.RAX)
                    x64_shr_cl(buf, X64Reg.RAX)
                    x64_sar_cl(buf, X64Reg.RAX)
                    x64_shl_imm(buf, X64Reg.RAX, 2)
                    x64_shr_imm(buf, X64Reg.RAX, 3)
                    x64_sar_imm(buf, X64Reg.RAX, 4)
                    x64_ror32_imm(buf, X64Reg.RAX, 5)
                    x64_ror32_cl(buf, X64Reg.RAX)
                    x64_bswap32(buf, X64Reg.RAX)
                    x64_bsr32(buf, X64Reg.RCX, X64Reg.RAX)
                    x64_cmp_rr(buf, X64Reg.RAX, X64Reg.RCX)
                    x64_cmp_ri32(buf, X64Reg.RAX, 0)
                    x64_test_rr(buf, X64Reg.RAX, X64Reg.RAX)
                    x64_setcc(buf, X64Cc.LE, X64Reg.RAX)
                    x64_cmovcc(buf, X64Cc.G, X64Reg.RAX, X64Reg.RCX)
                    x64_jcc_rel32(buf, X64Cc.NE, 16)
                    x64_jmp_rel32(buf, 8)
                    x64_call_rel32(buf, 32)
                    x64_call_rip_ind(buf, 0x200)
                    x64_mfence(buf)
                    x64_pop(buf, X64Reg.R12)
                    x64_pop(buf, X64Reg.RBP)
                    x64_ret(buf)
                    x64_int3(buf)

                    let insts: List<X64Inst> = x64_disasm_bytes(buf->as_slice(), 0x1000)
                    let errs: List<string> = x64_validate_stream(insts->as_slice())
                    print("count=" + string(insts->len()) + " errors=" + string(errs->len()))
                    let i: int = 0
                    while (i < insts->len())
                    {
                        print(x64_format_inst(insts->get(i)))
                        i = i + 1
                    }
                }
                """;

            RunResult run = CompileAndRun(source, "x64_core_roundtrip");
            Assert.True(run.Succeeded, run.Describe());

            string[] lines = run.StandardOutput.Trim().Split(Environment.NewLine);
            Assert.Equal("count=56 errors=0", lines[0]);
            Assert.Equal("nop", lines[1]);
            Assert.Equal("push rbp", lines[2]);
            Assert.Equal("push r12", lines[3]);
            Assert.Equal("mov rbp, rsp", lines[4]);
            Assert.Equal("sub rsp, 64", lines[5]);
            Assert.Equal("mov rax, -42", lines[6]);
            Assert.Equal("mov r8, 1311768467463790320", lines[7]);
            Assert.Equal("mov qword ptr [rbp - 8], rcx", lines[8]);
            Assert.Equal("mov rdx, qword ptr [rbp - 8]", lines[9]);
            Assert.Equal("mov dword ptr [rbp - 16], r9d", lines[10]);
            Assert.Equal("mov r10d, dword ptr [rbp - 16]", lines[11]);
            Assert.Equal("mov word ptr [rsp + 32], ax", lines[12]);
            Assert.Equal("mov byte ptr [r8], dl", lines[13]);
            Assert.Equal("movzx eax, byte ptr [rbp - 20]", lines[14]);
            Assert.Equal("movzx ecx, word ptr [rbp - 24]", lines[15]);
            Assert.Equal("movsx rax, al", lines[16]);
            Assert.Equal("movsx rax, ax", lines[17]);
            Assert.Equal("movsxd rax, ecx", lines[18]);
            Assert.Equal("lea r9, [rbp - 24]", lines[19]);
            Assert.Equal("imul rax, r8", lines[24]);
            Assert.Equal("cqo", lines[25]);
            Assert.Equal("idiv r10", lines[26]);
            Assert.Equal("ror eax, 5", lines[39]);
            Assert.Equal("ror eax, cl", lines[40]);
            Assert.Equal("bswap eax", lines[41]);
            Assert.Equal("bsr ecx, eax", lines[42]);
            Assert.Equal("setle al", lines[46]);
            Assert.Equal("cmovg rax, rcx", lines[47]);
            Assert.Equal("mfence", lines[52]);
            Assert.Equal("pop r12", lines[53]);
            Assert.Equal("pop rbp", lines[54]);
            Assert.Equal("ret", lines[55]);
            Assert.Equal("int3", lines[56]);
        }

        [Fact]
        public void LlvmAssemblerOracle_DecodesRealX64MachineCodeAndMatchesEncoderBytes()
        {
            string? zigPath = FindTool("zig");
            if (zigPath is null)
            {
                return;
            }

            const string assembly = """
                .intel_syntax noprefix
                .text
                    push rbp
                    mov rbp, rsp
                    sub rsp, 48
                    mov qword ptr [rbp - 8], rcx
                    mov rdx, qword ptr [rbp - 8]
                    mov dword ptr [rbp - 16], r9d
                    mov r10d, dword ptr [rbp - 16]
                    movzx eax, byte ptr [rbp - 20]
                    movzx ecx, word ptr [rbp - 24]
                    movsx rax, al
                    movsx rax, ax
                    movsxd rax, ecx
                    lea r9, [rbp - 24]
                    add rax, rcx
                    sub rax, rdx
                    imul rax, r8
                    cqo
                    idiv r10
                    neg rax
                    not rcx
                    and rax, rcx
                    or rax, rdx
                    xor rax, rax
                    shl rax, 2
                    shr rax, 3
                    sar rax, 4
                    ror eax, 5
                    ror eax, cl
                    bswap eax
                    bsr ecx, eax
                    cmp rax, rcx
                    test rax, rax
                    setle al
                    cmovg rax, rcx
                    mfence
                    mov rsp, rbp
                    pop rbp
                    ret
                """;

            using ScratchDirectory scratch = ScratchDirectory.Create("x64_llvm_oracle");
            string asmPath = Path.Combine(scratch.Path, "oracle.s");
            string objPath = Path.Combine(scratch.Path, "oracle.obj");
            File.WriteAllText(asmPath, assembly);

            ProcessStartInfo psi = new ProcessStartInfo
            {
                FileName = zigPath,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("cc");
            psi.ArgumentList.Add("-target");
            psi.ArgumentList.Add("x86_64-windows-gnu");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(asmPath);
            psi.ArgumentList.Add("-o");
            psi.ArgumentList.Add(objPath);

            using Process proc = Process.Start(psi)
                ?? throw new InvalidOperationException("Failed to launch zig cc.");
            string stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit(30_000);
            Assert.Equal(0, proc.ExitCode);
            Assert.True(File.Exists(objPath), stderr);

            byte[] llvmText = ExtractCoffTextSection(File.ReadAllBytes(objPath));
            Assert.True(llvmText.Length > 0);

            StringBuilder byteList = new StringBuilder();
            foreach (byte b in llvmText)
            {
                byteList.Append("    llvm_buf->push_u8(").Append(b).AppendLine(")");
            }

            string prolangProgram = $$"""
                import "io"
                import "collections/bytebuf"
                import "collections/list"
                import "x64"

                func main()
                {
                    let llvm_buf: ByteBuffer = ByteBuffer->new()
                {{byteList}}

                    let insts: List<X64Inst> = x64_disasm_bytes(llvm_buf->as_slice(), 0x1000)
                    let errs: List<string> = x64_validate_stream(insts->as_slice())
                    print("llvm_count=" + string(insts->len()) + " errors=" + string(errs->len()))
                    let i: int = 0
                    while (i < insts->len())
                    {
                        print(x64_format_inst(insts->get(i)))
                        i = i + 1
                    }

                    // Also verify our std/x64/enc produces byte-for-byte identical bytes for fixed-width forms
                    let ours: ByteBuffer = ByteBuffer->new()
                    x64_push(ours, X64Reg.RBP)
                    x64_mov_rr(ours, X64Reg.RBP, X64Reg.RSP)
                    x64_mov_mr64(ours, X64Reg.RBP, -8, X64Reg.RCX)
                    x64_mov_rm64(ours, X64Reg.RDX, X64Reg.RBP, -8)
                    x64_mov_mr32(ours, X64Reg.RBP, -16, X64Reg.R9)
                    x64_mov_rm32(ours, X64Reg.R10, X64Reg.RBP, -16)
                    x64_movzx_rm8(ours, X64Reg.RAX, X64Reg.RBP, -20)
                    x64_movzx_rm16(ours, X64Reg.RCX, X64Reg.RBP, -24)
                    x64_movsx_rr8(ours, X64Reg.RAX, X64Reg.RAX)
                    x64_movsx_rr16(ours, X64Reg.RAX, X64Reg.RAX)
                    x64_movsxd_rr(ours, X64Reg.RAX, X64Reg.RCX)
                    x64_lea_disp(ours, X64Reg.R9, X64Reg.RBP, -24)
                    x64_add_rr(ours, X64Reg.RAX, X64Reg.RCX)
                    x64_sub_rr(ours, X64Reg.RAX, X64Reg.RDX)
                    x64_imul_rr(ours, X64Reg.RAX, X64Reg.R8)
                    x64_cqo(ours)
                    x64_idiv64(ours, X64Reg.R10)
                    x64_neg64(ours, X64Reg.RAX)
                    x64_not64(ours, X64Reg.RCX)
                    x64_and_rr(ours, X64Reg.RAX, X64Reg.RCX)
                    x64_or_rr(ours, X64Reg.RAX, X64Reg.RDX)
                    x64_xor_rr(ours, X64Reg.RAX, X64Reg.RAX)
                    x64_shl_imm(ours, X64Reg.RAX, 2)
                    x64_shr_imm(ours, X64Reg.RAX, 3)
                    x64_sar_imm(ours, X64Reg.RAX, 4)
                    x64_ror32_imm(ours, X64Reg.RAX, 5)
                    x64_ror32_cl(ours, X64Reg.RAX)
                    x64_bswap32(ours, X64Reg.RAX)
                    x64_bsr32(ours, X64Reg.RCX, X64Reg.RAX)
                    x64_cmp_rr(ours, X64Reg.RAX, X64Reg.RCX)
                    x64_test_rr(ours, X64Reg.RAX, X64Reg.RAX)
                    x64_setcc(ours, X64Cc.LE, X64Reg.RAX)
                    x64_cmovcc(ours, X64Cc.G, X64Reg.RAX, X64Reg.RCX)
                    x64_mfence(ours)
                    x64_mov_rr(ours, X64Reg.RSP, X64Reg.RBP)
                    x64_pop(ours, X64Reg.RBP)
                    x64_ret(ours)

                    // Compare `ours` against LLVM bytes (skipping the 4-byte `sub rsp, 48` at index 4..8 where LLVM uses imm8 83 EC 30)
                    let llvm_s: [uint8] = llvm_buf->as_slice()
                    let ours_s: [uint8] = ours->as_slice()
                    let ok: bool = true
                    let oi: int = 0
                    while (oi < 4)
                    {
                        if (ours_s[oi] != llvm_s[oi]) { ok = false }
                        oi = oi + 1
                    }
                    let tail_len: int = ours_s.len - 4
                    let ti: int = 0
                    while (ti < tail_len)
                    {
                        if (ours_s[4 + ti] != llvm_s[8 + ti]) { ok = false }
                        ti = ti + 1
                    }
                    print("byte_exact=" + string(ok) + " matched_bytes=" + string(ours_s.len))
                }
                """;

            RunResult run = CompileAndRun(prolangProgram, "x64_llvm_decode");
            Assert.True(run.Succeeded, run.Describe());

            string[] lines = run.StandardOutput.Trim().Split(Environment.NewLine);
            Assert.Equal("llvm_count=38 errors=0", lines[0]);
            Assert.Equal("push rbp", lines[1]);
            Assert.Equal("mov rbp, rsp", lines[2]);
            Assert.Equal("sub rsp, 48", lines[3]);
            Assert.Equal("mov qword ptr [rbp - 8], rcx", lines[4]);
            Assert.Equal("mov rdx, qword ptr [rbp - 8]", lines[5]);
            Assert.Equal("mov dword ptr [rbp - 16], r9d", lines[6]);
            Assert.Equal("mov r10d, dword ptr [rbp - 16]", lines[7]);
            Assert.Equal("movzx eax, byte ptr [rbp - 20]", lines[8]);
            Assert.Equal("movzx ecx, word ptr [rbp - 24]", lines[9]);
            Assert.Equal("movsx rax, al", lines[10]);
            Assert.Equal("movsx rax, ax", lines[11]);
            Assert.Equal("movsxd rax, ecx", lines[12]);
            Assert.Equal("lea r9, [rbp - 24]", lines[13]);
            Assert.Equal("imul rax, r8", lines[16]);
            Assert.Equal("cqo", lines[17]);
            Assert.Equal("idiv r10", lines[18]);
            Assert.Equal("ror eax, 5", lines[27]);
            Assert.Equal("ror eax, cl", lines[28]);
            Assert.Equal("bswap eax", lines[29]);
            Assert.Equal("bsr ecx, eax", lines[30]);
            Assert.Equal("setle al", lines[33]);
            Assert.Equal("cmovg rax, rcx", lines[34]);
            Assert.Equal("mfence", lines[35]);
            Assert.Equal("ret", lines[38]);
            Assert.Equal("byte_exact=True matched_bytes=116", lines[39]);
        }

        #endregion

        #region Private Methods

        private static RunResult CompileAndRun(string source, string name)
        {
            using ScratchDirectory scratch = ScratchDirectory.Create(name);
            CompileResult compiled = CompilerHarness.CompileSource(scratch.Path, source, name);
            Assert.True(compiled.Succeeded, compiled.DiagnosticText);

            return ProgramRunner.Run(compiled.AssemblyPath!);
        }

        private static byte[] ExtractCoffTextSection(byte[] coff)
        {
            ushort machine = BinaryPrimitives.ReadUInt16LittleEndian(coff.AsSpan(0, 2));
            Assert.Equal((ushort)0x8664, machine);

            ushort numSections = BinaryPrimitives.ReadUInt16LittleEndian(coff.AsSpan(2, 2));
            ushort optHeaderSize = BinaryPrimitives.ReadUInt16LittleEndian(coff.AsSpan(16, 2));
            int sectionTableOffset = 20 + optHeaderSize;

            for (int i = 0; i < numSections; i++)
            {
                int headerOffset = sectionTableOffset + (i * 40);
                string sectionName = Encoding.ASCII.GetString(coff, headerOffset, 8).TrimEnd('\0');
                if (string.Equals(sectionName, ".text", StringComparison.Ordinal))
                {
                    int rawSize = BinaryPrimitives.ReadInt32LittleEndian(coff.AsSpan(headerOffset + 16, 4));
                    int rawPtr = BinaryPrimitives.ReadInt32LittleEndian(coff.AsSpan(headerOffset + 20, 4));
                    byte[] text = new byte[rawSize];
                    Buffer.BlockCopy(coff, rawPtr, text, 0, rawSize);
                    return text;
                }
            }

            throw new InvalidOperationException("COFF object did not contain a .text section.");
        }

        private static string? FindTool(string toolName)
        {
            string? pathEnv = Environment.GetEnvironmentVariable("PATH");
            if (string.IsNullOrWhiteSpace(pathEnv))
            {
                return null;
            }

            string[] extensions = OperatingSystem.IsWindows() ? [".exe", ".cmd", ".bat", ""] : [""];
            foreach (string dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                foreach (string ext in extensions)
                {
                    string candidate = Path.Combine(dir.Trim(), toolName + ext);
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
            }

            return null;
        }

        #endregion

    }
}
