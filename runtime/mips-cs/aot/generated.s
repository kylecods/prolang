.set noreorder
.text
.globl Arithmetic_MakeInt32
.type Arithmetic_MakeInt32, @function
.ent Arithmetic_MakeInt32
Arithmetic_MakeInt32:
addiu $sp,$sp,-256
sw $ra,252($sp)
sw $s0,248($sp)
addiu $s0,$sp,32
sw $4,0($sp)
.LArithmetic_MakeInt32_0000: # ldloca.s
addiu $t0,$sp,16
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_MakeInt32_0002: # initobj
addiu $s0,$s0,-4
lw $t0,0($s0)
sw $zero,0($t0)
sw $zero,4($t0)
.LArithmetic_MakeInt32_0008: # ldloca.s
addiu $t0,$sp,16
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_MakeInt32_000a: # ldc.i4.1
li $t0,1
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_MakeInt32_000b: # stfld
addiu $s0,$s0,-4
lw $t1,0($s0)
addiu $s0,$s0,-4
lw $t0,0($s0)
sw $t1,0($t0)
.LArithmetic_MakeInt32_0010: # ldloca.s
addiu $t0,$sp,16
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_MakeInt32_0012: # ldarg.0
lw $t0,0($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_MakeInt32_0013: # stfld
addiu $s0,$s0,-4
lw $t1,0($s0)
addiu $s0,$s0,-4
lw $t0,0($s0)
sw $t1,4($t0)
.LArithmetic_MakeInt32_0018: # ldloc.0
addiu $t0,$sp,16
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_MakeInt32_0019: # ret
addiu $s0,$s0,-4
lw $v0,0($s0)
lw $v1,4($v0)
lw $v0,0($v0)
lw $ra,252($sp)
lw $s0,248($sp)
jr $ra
addiu $sp,$sp,256
.end Arithmetic_MakeInt32
.size Arithmetic_MakeInt32,.-Arithmetic_MakeInt32
.globl Arithmetic_IsTruthy
.type Arithmetic_IsTruthy, @function
.ent Arithmetic_IsTruthy
Arithmetic_IsTruthy:
addiu $sp,$sp,-256
sw $ra,252($sp)
sw $s0,248($sp)
addiu $s0,$sp,32
sw $4,0($sp)
.LArithmetic_IsTruthy_0000: # ldarg.0
lw $t0,0($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_IsTruthy_0001: # ldfld
addiu $s0,$s0,-4
lw $t0,0($s0)
lw $t0,0($t0)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_IsTruthy_0006: # brfalse.s
addiu $s0,$s0,-4
lw $t0,0($s0)
beq $t0,$zero,.LArithmetic_IsTruthy_001d
nop
.LArithmetic_IsTruthy_0008: # ldarg.0
lw $t0,0($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_IsTruthy_0009: # ldfld
addiu $s0,$s0,-4
lw $t0,0($s0)
lw $t0,0($t0)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_IsTruthy_000e: # ldc.i4.1
li $t0,1
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_IsTruthy_000f: # bne.un.s
addiu $s0,$s0,-4
lw $t1,0($s0)
addiu $s0,$s0,-4
lw $t0,0($s0)
bne $t0,$t1,.LArithmetic_IsTruthy_001b
nop
.LArithmetic_IsTruthy_0011: # ldarg.0
lw $t0,0($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_IsTruthy_0012: # ldfld
addiu $s0,$s0,-4
lw $t0,0($s0)
lw $t0,4($t0)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_IsTruthy_0017: # ldc.i4.0
li $t0,0
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_IsTruthy_0018: # cgt.un
addiu $s0,$s0,-4
lw $t1,0($s0)
addiu $s0,$s0,-4
lw $t0,0($s0)
sltu $t0,$t1,$t0
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_IsTruthy_001a: # ret
addiu $s0,$s0,-4
lw $v0,0($s0)
lw $ra,252($sp)
lw $s0,248($sp)
jr $ra
addiu $sp,$sp,256
.LArithmetic_IsTruthy_001b: # ldc.i4.1
li $t0,1
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_IsTruthy_001c: # ret
addiu $s0,$s0,-4
lw $v0,0($s0)
lw $ra,252($sp)
lw $s0,248($sp)
jr $ra
addiu $sp,$sp,256
.LArithmetic_IsTruthy_001d: # ldc.i4.0
li $t0,0
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_IsTruthy_001e: # ret
addiu $s0,$s0,-4
lw $v0,0($s0)
lw $ra,252($sp)
lw $s0,248($sp)
jr $ra
addiu $sp,$sp,256
.end Arithmetic_IsTruthy
.size Arithmetic_IsTruthy,.-Arithmetic_IsTruthy
.globl Arithmetic_ExpectInt32
.type Arithmetic_ExpectInt32, @function
.ent Arithmetic_ExpectInt32
Arithmetic_ExpectInt32:
addiu $sp,$sp,-256
sw $ra,252($sp)
sw $s0,248($sp)
addiu $s0,$sp,32
sw $4,0($sp)
.LArithmetic_ExpectInt32_0000: # ldarg.0
lw $t0,0($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_ExpectInt32_0001: # ldfld
addiu $s0,$s0,-4
lw $t0,0($s0)
lw $t0,0($t0)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_ExpectInt32_0006: # ldc.i4.1
li $t0,1
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_ExpectInt32_0007: # beq.s
addiu $s0,$s0,-4
lw $t1,0($s0)
addiu $s0,$s0,-4
lw $t0,0($s0)
beq $t0,$t1,.LArithmetic_ExpectInt32_0014
nop
.LArithmetic_ExpectInt32_0009: # ldstr
la $t0,.LC0
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_ExpectInt32_000e: # call
addiu $s0,$s0,-4
lw $4,0($s0)
jal Runtime_Fail
nop
sw $v0,0($s0)
addiu $s0,$s0,4
.LArithmetic_ExpectInt32_0013: # pop
addiu $s0,$s0,-4
lw $t0,0($s0)
.LArithmetic_ExpectInt32_0014: # ldarg.0
lw $t0,0($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_ExpectInt32_0015: # ldfld
addiu $s0,$s0,-4
lw $t0,0($s0)
lw $t0,4($t0)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_ExpectInt32_001a: # ret
addiu $s0,$s0,-4
lw $v0,0($s0)
lw $ra,252($sp)
lw $s0,248($sp)
jr $ra
addiu $sp,$sp,256
.end Arithmetic_ExpectInt32
.size Arithmetic_ExpectInt32,.-Arithmetic_ExpectInt32
.globl Metadata_ReadU8
.type Metadata_ReadU8, @function
.ent Metadata_ReadU8
Metadata_ReadU8:
addiu $sp,$sp,-256
sw $ra,252($sp)
sw $s0,248($sp)
addiu $s0,$sp,32
sw $4,0($sp)
.LMetadata_ReadU8_0000: # ldarg.0
lw $t0,0($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LMetadata_ReadU8_0001: # ldc.i4.1
li $t0,1
sw $t0,0($s0)
addiu $s0,$s0,4
.LMetadata_ReadU8_0002: # call
addiu $s0,$s0,-4
lw $5,0($s0)
addiu $s0,$s0,-4
lw $4,0($s0)
jal Metadata_Consume
nop
sw $v0,0($s0)
addiu $s0,$s0,4
.LMetadata_ReadU8_0007: # stloc.0
addiu $s0,$s0,-4
lw $t0,0($s0)
sw $t0,16($sp)
.LMetadata_ReadU8_0008: # ldsfld
la $t0,Metadata_Image
lw $t0,0($t0)
sw $t0,0($s0)
addiu $s0,$s0,4
.LMetadata_ReadU8_000d: # ldloc.0
lw $t0,16($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LMetadata_ReadU8_000e: # ldelem.u1
addiu $s0,$s0,-4
lw $t1,0($s0)
addiu $s0,$s0,-4
lw $t0,0($s0)
bne $t0,$zero,.Lok0
nop
la $a0,.LC1
jal Runtime_Fail
nop
.Lok0:
lw $t2,-16($t0)
sltu $t2,$t1,$t2
bne $t2,$zero,.Lok1
nop
la $a0,.LC2
jal Runtime_Fail
nop
.Lok1:
addu $t0,$t0,$t1
lbu $t0,0($t0)
sw $t0,0($s0)
addiu $s0,$s0,4
.LMetadata_ReadU8_000f: # ret
addiu $s0,$s0,-4
lw $v0,0($s0)
lw $ra,252($sp)
lw $s0,248($sp)
jr $ra
addiu $sp,$sp,256
.end Metadata_ReadU8
.size Metadata_ReadU8,.-Metadata_ReadU8
.globl Arithmetic_Binary
.type Arithmetic_Binary, @function
.ent Arithmetic_Binary
Arithmetic_Binary:
addiu $sp,$sp,-256
sw $ra,252($sp)
sw $s0,248($sp)
addiu $s0,$sp,32
sw $4,0($sp)
sw $5,4($sp)
sw $6,8($sp)
.LArithmetic_Binary_0000: # ldarg.0
lw $t0,0($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_0001: # ldc.i4.s
li $t0,88
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_0003: # sub
addiu $s0,$s0,-4
lw $t1,0($s0)
addiu $s0,$s0,-4
lw $t0,0($s0)
subu $t0,$t0,$t1
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_0004: # switch
addiu $s0,$s0,-4
lw $t0,0($s0)
li $t1,0
beq $t0,$t1,.LArithmetic_Binary_005e
nop
li $t1,1
beq $t0,$t1,.LArithmetic_Binary_0062
nop
li $t1,2
beq $t0,$t1,.LArithmetic_Binary_0066
nop
li $t1,3
beq $t0,$t1,.LArithmetic_Binary_006a
nop
li $t1,4
beq $t0,$t1,.LArithmetic_Binary_0093
nop
li $t1,5
beq $t0,$t1,.LArithmetic_Binary_00a5
nop
li $t1,6
beq $t0,$t1,.LArithmetic_Binary_00bd
nop
li $t1,7
beq $t0,$t1,.LArithmetic_Binary_00cf
nop
li $t1,8
beq $t0,$t1,.LArithmetic_Binary_00d3
nop
li $t1,9
beq $t0,$t1,.LArithmetic_Binary_00d7
nop
li $t1,10
beq $t0,$t1,.LArithmetic_Binary_00db
nop
li $t1,11
beq $t0,$t1,.LArithmetic_Binary_00e5
nop
li $t1,12
beq $t0,$t1,.LArithmetic_Binary_00ef
nop
.LArithmetic_Binary_003d: # ldarg.0
lw $t0,0($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_003e: # ldc.i4
li $t0,65026
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_0043: # sub
addiu $s0,$s0,-4
lw $t1,0($s0)
addiu $s0,$s0,-4
lw $t0,0($s0)
subu $t0,$t0,$t1
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_0044: # switch
addiu $s0,$s0,-4
lw $t0,0($s0)
li $t1,0
beq $t0,$t1,.LArithmetic_Binary_00f9
nop
li $t1,1
beq $t0,$t1,.LArithmetic_Binary_00fe
nop
li $t1,2
beq $t0,$t1,.LArithmetic_Binary_0103
nop
li $t1,3
beq $t0,$t1,.LArithmetic_Binary_0108
nop
.LArithmetic_Binary_0059: # br
b .LArithmetic_Binary_010d
nop
.LArithmetic_Binary_005e: # ldarg.1
lw $t0,4($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_005f: # ldarg.2
lw $t0,8($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_0060: # add
addiu $s0,$s0,-4
lw $t1,0($s0)
addiu $s0,$s0,-4
lw $t0,0($s0)
addu $t0,$t0,$t1
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_0061: # ret
addiu $s0,$s0,-4
lw $v0,0($s0)
lw $ra,252($sp)
lw $s0,248($sp)
jr $ra
addiu $sp,$sp,256
.LArithmetic_Binary_0062: # ldarg.1
lw $t0,4($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_0063: # ldarg.2
lw $t0,8($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_0064: # sub
addiu $s0,$s0,-4
lw $t1,0($s0)
addiu $s0,$s0,-4
lw $t0,0($s0)
subu $t0,$t0,$t1
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_0065: # ret
addiu $s0,$s0,-4
lw $v0,0($s0)
lw $ra,252($sp)
lw $s0,248($sp)
jr $ra
addiu $sp,$sp,256
.LArithmetic_Binary_0066: # ldarg.1
lw $t0,4($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_0067: # ldarg.2
lw $t0,8($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_0068: # mul
addiu $s0,$s0,-4
lw $t1,0($s0)
addiu $s0,$s0,-4
lw $t0,0($s0)
mult $t0,$t1
mflo $t0
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_0069: # ret
addiu $s0,$s0,-4
lw $v0,0($s0)
lw $ra,252($sp)
lw $s0,248($sp)
jr $ra
addiu $sp,$sp,256
.LArithmetic_Binary_006a: # ldarg.2
lw $t0,8($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_006b: # brtrue.s
addiu $s0,$s0,-4
lw $t0,0($s0)
bne $t0,$zero,.LArithmetic_Binary_0078
nop
.LArithmetic_Binary_006d: # ldstr
la $t0,.LC3
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_0072: # call
addiu $s0,$s0,-4
lw $4,0($s0)
jal Runtime_Fail
nop
sw $v0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_0077: # pop
addiu $s0,$s0,-4
lw $t0,0($s0)
.LArithmetic_Binary_0078: # ldarg.1
lw $t0,4($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_0079: # ldc.i4
li $t0,-2147483648
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_007e: # bne.un.s
addiu $s0,$s0,-4
lw $t1,0($s0)
addiu $s0,$s0,-4
lw $t0,0($s0)
bne $t0,$t1,.LArithmetic_Binary_008f
nop
.LArithmetic_Binary_0080: # ldarg.2
lw $t0,8($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_0081: # ldc.i4.m1
li $t0,-1
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_0082: # bne.un.s
addiu $s0,$s0,-4
lw $t1,0($s0)
addiu $s0,$s0,-4
lw $t0,0($s0)
bne $t0,$t1,.LArithmetic_Binary_008f
nop
.LArithmetic_Binary_0084: # ldstr
la $t0,.LC4
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_0089: # call
addiu $s0,$s0,-4
lw $4,0($s0)
jal Runtime_Fail
nop
sw $v0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_008e: # pop
addiu $s0,$s0,-4
lw $t0,0($s0)
.LArithmetic_Binary_008f: # ldarg.1
lw $t0,4($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_0090: # ldarg.2
lw $t0,8($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_0091: # div
addiu $s0,$s0,-4
lw $t1,0($s0)
addiu $s0,$s0,-4
lw $t0,0($s0)
div $zero,$t0,$t1
mflo $t0
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_0092: # ret
addiu $s0,$s0,-4
lw $v0,0($s0)
lw $ra,252($sp)
lw $s0,248($sp)
jr $ra
addiu $sp,$sp,256
.LArithmetic_Binary_0093: # ldarg.2
lw $t0,8($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_0094: # brtrue.s
addiu $s0,$s0,-4
lw $t0,0($s0)
bne $t0,$zero,.LArithmetic_Binary_00a1
nop
.LArithmetic_Binary_0096: # ldstr
la $t0,.LC3
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_009b: # call
addiu $s0,$s0,-4
lw $4,0($s0)
jal Runtime_Fail
nop
sw $v0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00a0: # pop
addiu $s0,$s0,-4
lw $t0,0($s0)
.LArithmetic_Binary_00a1: # ldarg.1
lw $t0,4($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00a2: # ldarg.2
lw $t0,8($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00a3: # div.un
addiu $s0,$s0,-4
lw $t1,0($s0)
addiu $s0,$s0,-4
lw $t0,0($s0)
divu $zero,$t0,$t1
mflo $t0
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00a4: # ret
addiu $s0,$s0,-4
lw $v0,0($s0)
lw $ra,252($sp)
lw $s0,248($sp)
jr $ra
addiu $sp,$sp,256
.LArithmetic_Binary_00a5: # ldarg.2
lw $t0,8($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00a6: # brtrue.s
addiu $s0,$s0,-4
lw $t0,0($s0)
bne $t0,$zero,.LArithmetic_Binary_00b3
nop
.LArithmetic_Binary_00a8: # ldstr
la $t0,.LC3
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00ad: # call
addiu $s0,$s0,-4
lw $4,0($s0)
jal Runtime_Fail
nop
sw $v0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00b2: # pop
addiu $s0,$s0,-4
lw $t0,0($s0)
.LArithmetic_Binary_00b3: # ldarg.2
lw $t0,8($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00b4: # ldc.i4.m1
li $t0,-1
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00b5: # beq.s
addiu $s0,$s0,-4
lw $t1,0($s0)
addiu $s0,$s0,-4
lw $t0,0($s0)
beq $t0,$t1,.LArithmetic_Binary_00bb
nop
.LArithmetic_Binary_00b7: # ldarg.1
lw $t0,4($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00b8: # ldarg.2
lw $t0,8($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00b9: # rem
addiu $s0,$s0,-4
lw $t1,0($s0)
addiu $s0,$s0,-4
lw $t0,0($s0)
div $zero,$t0,$t1
mfhi $t0
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00ba: # ret
addiu $s0,$s0,-4
lw $v0,0($s0)
lw $ra,252($sp)
lw $s0,248($sp)
jr $ra
addiu $sp,$sp,256
.LArithmetic_Binary_00bb: # ldc.i4.0
li $t0,0
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00bc: # ret
addiu $s0,$s0,-4
lw $v0,0($s0)
lw $ra,252($sp)
lw $s0,248($sp)
jr $ra
addiu $sp,$sp,256
.LArithmetic_Binary_00bd: # ldarg.2
lw $t0,8($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00be: # brtrue.s
addiu $s0,$s0,-4
lw $t0,0($s0)
bne $t0,$zero,.LArithmetic_Binary_00cb
nop
.LArithmetic_Binary_00c0: # ldstr
la $t0,.LC3
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00c5: # call
addiu $s0,$s0,-4
lw $4,0($s0)
jal Runtime_Fail
nop
sw $v0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00ca: # pop
addiu $s0,$s0,-4
lw $t0,0($s0)
.LArithmetic_Binary_00cb: # ldarg.1
lw $t0,4($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00cc: # ldarg.2
lw $t0,8($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00cd: # rem.un
addiu $s0,$s0,-4
lw $t1,0($s0)
addiu $s0,$s0,-4
lw $t0,0($s0)
divu $zero,$t0,$t1
mfhi $t0
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00ce: # ret
addiu $s0,$s0,-4
lw $v0,0($s0)
lw $ra,252($sp)
lw $s0,248($sp)
jr $ra
addiu $sp,$sp,256
.LArithmetic_Binary_00cf: # ldarg.1
lw $t0,4($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00d0: # ldarg.2
lw $t0,8($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00d1: # and
addiu $s0,$s0,-4
lw $t1,0($s0)
addiu $s0,$s0,-4
lw $t0,0($s0)
and $t0,$t0,$t1
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00d2: # ret
addiu $s0,$s0,-4
lw $v0,0($s0)
lw $ra,252($sp)
lw $s0,248($sp)
jr $ra
addiu $sp,$sp,256
.LArithmetic_Binary_00d3: # ldarg.1
lw $t0,4($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00d4: # ldarg.2
lw $t0,8($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00d5: # or
addiu $s0,$s0,-4
lw $t1,0($s0)
addiu $s0,$s0,-4
lw $t0,0($s0)
or $t0,$t0,$t1
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00d6: # ret
addiu $s0,$s0,-4
lw $v0,0($s0)
lw $ra,252($sp)
lw $s0,248($sp)
jr $ra
addiu $sp,$sp,256
.LArithmetic_Binary_00d7: # ldarg.1
lw $t0,4($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00d8: # ldarg.2
lw $t0,8($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00d9: # xor
addiu $s0,$s0,-4
lw $t1,0($s0)
addiu $s0,$s0,-4
lw $t0,0($s0)
xor $t0,$t0,$t1
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00da: # ret
addiu $s0,$s0,-4
lw $v0,0($s0)
lw $ra,252($sp)
lw $s0,248($sp)
jr $ra
addiu $sp,$sp,256
.LArithmetic_Binary_00db: # ldarg.1
lw $t0,4($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00dc: # ldarg.2
lw $t0,8($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00dd: # ldc.i4.s
li $t0,31
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00df: # and
addiu $s0,$s0,-4
lw $t1,0($s0)
addiu $s0,$s0,-4
lw $t0,0($s0)
and $t0,$t0,$t1
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00e0: # ldc.i4.s
li $t0,31
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00e2: # and
addiu $s0,$s0,-4
lw $t1,0($s0)
addiu $s0,$s0,-4
lw $t0,0($s0)
and $t0,$t0,$t1
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00e3: # shl
addiu $s0,$s0,-4
lw $t1,0($s0)
addiu $s0,$s0,-4
lw $t0,0($s0)
sllv $t0,$t0,$t1
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00e4: # ret
addiu $s0,$s0,-4
lw $v0,0($s0)
lw $ra,252($sp)
lw $s0,248($sp)
jr $ra
addiu $sp,$sp,256
.LArithmetic_Binary_00e5: # ldarg.1
lw $t0,4($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00e6: # ldarg.2
lw $t0,8($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00e7: # ldc.i4.s
li $t0,31
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00e9: # and
addiu $s0,$s0,-4
lw $t1,0($s0)
addiu $s0,$s0,-4
lw $t0,0($s0)
and $t0,$t0,$t1
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00ea: # ldc.i4.s
li $t0,31
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00ec: # and
addiu $s0,$s0,-4
lw $t1,0($s0)
addiu $s0,$s0,-4
lw $t0,0($s0)
and $t0,$t0,$t1
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00ed: # shr
addiu $s0,$s0,-4
lw $t1,0($s0)
addiu $s0,$s0,-4
lw $t0,0($s0)
srav $t0,$t0,$t1
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00ee: # ret
addiu $s0,$s0,-4
lw $v0,0($s0)
lw $ra,252($sp)
lw $s0,248($sp)
jr $ra
addiu $sp,$sp,256
.LArithmetic_Binary_00ef: # ldarg.1
lw $t0,4($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00f0: # ldarg.2
lw $t0,8($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00f1: # ldc.i4.s
li $t0,31
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00f3: # and
addiu $s0,$s0,-4
lw $t1,0($s0)
addiu $s0,$s0,-4
lw $t0,0($s0)
and $t0,$t0,$t1
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00f4: # ldc.i4.s
li $t0,31
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00f6: # and
addiu $s0,$s0,-4
lw $t1,0($s0)
addiu $s0,$s0,-4
lw $t0,0($s0)
and $t0,$t0,$t1
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00f7: # shr.un
addiu $s0,$s0,-4
lw $t1,0($s0)
addiu $s0,$s0,-4
lw $t0,0($s0)
srlv $t0,$t0,$t1
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00f8: # ret
addiu $s0,$s0,-4
lw $v0,0($s0)
lw $ra,252($sp)
lw $s0,248($sp)
jr $ra
addiu $sp,$sp,256
.LArithmetic_Binary_00f9: # ldarg.1
lw $t0,4($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00fa: # ldarg.2
lw $t0,8($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00fb: # cgt
addiu $s0,$s0,-4
lw $t1,0($s0)
addiu $s0,$s0,-4
lw $t0,0($s0)
slt $t0,$t1,$t0
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00fd: # ret
addiu $s0,$s0,-4
lw $v0,0($s0)
lw $ra,252($sp)
lw $s0,248($sp)
jr $ra
addiu $sp,$sp,256
.LArithmetic_Binary_00fe: # ldarg.1
lw $t0,4($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_00ff: # ldarg.2
lw $t0,8($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_0100: # cgt.un
addiu $s0,$s0,-4
lw $t1,0($s0)
addiu $s0,$s0,-4
lw $t0,0($s0)
sltu $t0,$t1,$t0
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_0102: # ret
addiu $s0,$s0,-4
lw $v0,0($s0)
lw $ra,252($sp)
lw $s0,248($sp)
jr $ra
addiu $sp,$sp,256
.LArithmetic_Binary_0103: # ldarg.1
lw $t0,4($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_0104: # ldarg.2
lw $t0,8($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_0105: # clt
addiu $s0,$s0,-4
lw $t1,0($s0)
addiu $s0,$s0,-4
lw $t0,0($s0)
slt $t0,$t0,$t1
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_0107: # ret
addiu $s0,$s0,-4
lw $v0,0($s0)
lw $ra,252($sp)
lw $s0,248($sp)
jr $ra
addiu $sp,$sp,256
.LArithmetic_Binary_0108: # ldarg.1
lw $t0,4($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_0109: # ldarg.2
lw $t0,8($sp)
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_010a: # clt.un
addiu $s0,$s0,-4
lw $t1,0($s0)
addiu $s0,$s0,-4
lw $t0,0($s0)
sltu $t0,$t0,$t1
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_010c: # ret
addiu $s0,$s0,-4
lw $v0,0($s0)
lw $ra,252($sp)
lw $s0,248($sp)
jr $ra
addiu $sp,$sp,256
.LArithmetic_Binary_010d: # ldstr
la $t0,.LC5
sw $t0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_0112: # call
addiu $s0,$s0,-4
lw $4,0($s0)
jal Runtime_Fail
nop
sw $v0,0($s0)
addiu $s0,$s0,4
.LArithmetic_Binary_0117: # ret
addiu $s0,$s0,-4
lw $v0,0($s0)
lw $ra,252($sp)
lw $s0,248($sp)
jr $ra
addiu $sp,$sp,256
.end Arithmetic_Binary
.size Arithmetic_Binary,.-Arithmetic_Binary
.section .rodata
.LC0:
.byte 101,120,112,101,99,116,101,100,32,97,110,32,105,110,116,51,50,32,118,97,108,117,101,0
.LC1:
.byte 110,117,108,108,32,97,114,114,97,121,0
.LC2:
.byte 97,114,114,97,121,32,105,110,100,101,120,32,111,117,116,32,111,102,32,98,111,117,110,100,115,0
.LC3:
.byte 100,105,118,105,115,105,111,110,32,98,121,32,122,101,114,111,0
.LC4:
.byte 105,110,116,51,50,32,100,105,118,105,115,105,111,110,32,111,118,101,114,102,108,111,119,0
.LC5:
.byte 97,114,105,116,104,109,101,116,105,99,32,111,112,101,114,97,116,105,111,110,0
