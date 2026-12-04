	.file	1 "abi2.c"
	.section .mdebug.eabi32
	.previous
	.section .gcc_compiled_long32
	.previous
	.nan	legacy
	.module	singlefloat
	.module	nooddspreg
	.module	arch=allegrex
	.text
	.section	.text.caller9,"ax",@progbits
	.align	2
	.globl	caller9
	.set	nomips16
	.set	nomicromips
	.ent	caller9
	.type	caller9, @function
caller9:
	.frame	$sp,16,$31		# vars= 0, regs= 1/0, args= 8, gp= 0
	.mask	0x80000000,-4
	.fmask	0x00000000,0
	.set	noreorder
	.set	nomacro
	addiu	$sp,$sp,-16
	li	$2,99			# 0x63
	li	$11,88			# 0x58
	sw	$2,0($sp)
	li	$10,77			# 0x4d
	li	$9,66			# 0x42
	li	$8,55			# 0x37
	li	$7,44			# 0x2c
	li	$6,33			# 0x21
	li	$5,22			# 0x16
	sw	$31,12($sp)
	jal	ext9
	li	$4,11			# 0xb

	lw	$31,12($sp)
	jr	$31
	addiu	$sp,$sp,16

	.set	macro
	.set	reorder
	.end	caller9
	.size	caller9, .-caller9
	.section	.text.callee9,"ax",@progbits
	.align	2
	.globl	callee9
	.set	nomips16
	.set	nomicromips
	.ent	callee9
	.type	callee9, @function
callee9:
	.frame	$sp,0,$31		# vars= 0, regs= 0/0, args= 0, gp= 0
	.mask	0x00000000,0
	.fmask	0x00000000,0
	.set	noreorder
	.set	nomacro
	lw	$12,0($sp)
	sll	$3,$9,1
	sll	$11,$11,3
	sll	$2,$12,3
	addu	$2,$2,$12
	addu	$3,$3,$9
	addu	$2,$2,$11
	sll	$3,$3,1
	sll	$9,$10,3
	addu	$2,$2,$3
	subu	$9,$9,$10
	addu	$2,$2,$9
	sll	$7,$7,2
	addu	$2,$2,$7
	sll	$3,$8,2
	addu	$8,$3,$8
	addu	$2,$2,$4
	sll	$3,$6,1
	addu	$2,$2,$8
	addu	$3,$3,$6
	addu	$2,$2,$3
	sll	$5,$5,1
	jr	$31
	addu	$2,$2,$5

	.set	macro
	.set	reorder
	.end	callee9
	.size	callee9, .-callee9
	.section	.text.caller_value,"ax",@progbits
	.align	2
	.globl	caller_value
	.set	nomips16
	.set	nomicromips
	.ent	caller_value
	.type	caller_value, @function
caller_value:
	.frame	$sp,16,$31		# vars= 8, regs= 1/0, args= 0, gp= 0
	.mask	0x80000000,-4
	.fmask	0x00000000,0
	.set	noreorder
	.set	nomacro
	addiu	$sp,$sp,-16
	li	$2,123			# 0x7b
	move	$5,$sp
	sw	$2,0($sp)
	li	$6,99			# 0x63
	li	$2,456			# 0x1c8
	li	$4,42			# 0x2a
	sw	$31,12($sp)
	jal	ext_value
	sw	$2,4($sp)

	lw	$31,12($sp)
	jr	$31
	addiu	$sp,$sp,16

	.set	macro
	.set	reorder
	.end	caller_value
	.size	caller_value, .-caller_value
	.section	.text.callee_value,"ax",@progbits
	.align	2
	.globl	callee_value
	.set	nomips16
	.set	nomicromips
	.ent	callee_value
	.type	callee_value, @function
callee_value:
	.frame	$sp,0,$31		# vars= 0, regs= 0/0, args= 0, gp= 0
	.mask	0x00000000,0
	.fmask	0x00000000,0
	.set	noreorder
	.set	nomacro
	lw	$2,4($5)
	lw	$3,0($5)
	addu	$3,$3,$2
	addu	$3,$3,$6
	jr	$31
	addu	$2,$3,$4

	.set	macro
	.set	reorder
	.end	callee_value
	.size	callee_value, .-callee_value
	.section	.text.ret_u8,"ax",@progbits
	.align	2
	.globl	ret_u8
	.set	nomips16
	.set	nomicromips
	.ent	ret_u8
	.type	ret_u8, @function
ret_u8:
	.frame	$sp,0,$31		# vars= 0, regs= 0/0, args= 0, gp= 0
	.mask	0x00000000,0
	.fmask	0x00000000,0
	.set	noreorder
	.set	nomacro
	jr	$31
	andi	$2,$4,0x00ff

	.set	macro
	.set	reorder
	.end	ret_u8
	.size	ret_u8, .-ret_u8
	.section	.text.ret_u16,"ax",@progbits
	.align	2
	.globl	ret_u16
	.set	nomips16
	.set	nomicromips
	.ent	ret_u16
	.type	ret_u16, @function
ret_u16:
	.frame	$sp,0,$31		# vars= 0, regs= 0/0, args= 0, gp= 0
	.mask	0x00000000,0
	.fmask	0x00000000,0
	.set	noreorder
	.set	nomacro
	jr	$31
	andi	$2,$4,0xffff

	.set	macro
	.set	reorder
	.end	ret_u16
	.size	ret_u16, .-ret_u16
	.section	.text.ret_bool,"ax",@progbits
	.align	2
	.globl	ret_bool
	.set	nomips16
	.set	nomicromips
	.ent	ret_bool
	.type	ret_bool, @function
ret_bool:
	.frame	$sp,0,$31		# vars= 0, regs= 0/0, args= 0, gp= 0
	.mask	0x00000000,0
	.fmask	0x00000000,0
	.set	noreorder
	.set	nomacro
	jr	$31
	sltu	$2,$0,$4

	.set	macro
	.set	reorder
	.end	ret_bool
	.size	ret_bool, .-ret_bool
	.section	.text.use_u8,"ax",@progbits
	.align	2
	.globl	use_u8
	.set	nomips16
	.set	nomicromips
	.ent	use_u8
	.type	use_u8, @function
use_u8:
	.frame	$sp,8,$31		# vars= 0, regs= 1/0, args= 0, gp= 0
	.mask	0x80000000,-4
	.fmask	0x00000000,0
	.set	noreorder
	.set	nomacro
	addiu	$sp,$sp,-8
	sw	$31,4($sp)
	jal	ext_u8
	nop

	lw	$31,4($sp)
	addiu	$2,$2,1234
	jr	$31
	addiu	$sp,$sp,8

	.set	macro
	.set	reorder
	.end	use_u8
	.size	use_u8, .-use_u8
	.section	.text.use_u16,"ax",@progbits
	.align	2
	.globl	use_u16
	.set	nomips16
	.set	nomicromips
	.ent	use_u16
	.type	use_u16, @function
use_u16:
	.frame	$sp,8,$31		# vars= 0, regs= 1/0, args= 0, gp= 0
	.mask	0x80000000,-4
	.fmask	0x00000000,0
	.set	noreorder
	.set	nomacro
	addiu	$sp,$sp,-8
	sw	$31,4($sp)
	jal	ext_u16
	nop

	lw	$31,4($sp)
	addiu	$2,$2,1234
	jr	$31
	addiu	$sp,$sp,8

	.set	macro
	.set	reorder
	.end	use_u16
	.size	use_u16, .-use_u16
	.section	.text.use_bool,"ax",@progbits
	.align	2
	.globl	use_bool
	.set	nomips16
	.set	nomicromips
	.ent	use_bool
	.type	use_bool, @function
use_bool:
	.frame	$sp,8,$31		# vars= 0, regs= 1/0, args= 0, gp= 0
	.mask	0x80000000,-4
	.fmask	0x00000000,0
	.set	noreorder
	.set	nomacro
	addiu	$sp,$sp,-8
	sw	$31,4($sp)
	jal	ext_bool
	nop

	lw	$31,4($sp)
	addiu	$2,$2,1234
	jr	$31
	addiu	$sp,$sp,8

	.set	macro
	.set	reorder
	.end	use_bool
	.size	use_bool, .-use_bool
	.section	.text.saved_regs,"ax",@progbits
	.align	2
	.globl	saved_regs
	.set	nomips16
	.set	nomicromips
	.ent	saved_regs
	.type	saved_regs, @function
saved_regs:
	.frame	$sp,56,$31		# vars= 8, regs= 10/0, args= 8, gp= 0
	.mask	0xc0ff0000,-4
	.fmask	0x00000000,0
	addiu	$sp,$sp,-56
	sw	$31,52($sp)
	sw	$fp,48($sp)
	sw	$23,44($sp)
	sw	$22,40($sp)
	sw	$21,36($sp)
	sw	$20,32($sp)
	sw	$19,28($sp)
	sw	$18,24($sp)
	sw	$17,20($sp)
	sw	$16,16($sp)
	sw	$4,8($sp)
	lw	$2,56($sp)
	.set	noreorder
	.set	nomacro
	jal	ext9
	sw	$2,0($sp)
	.set	macro
	.set	reorder

	lw	$4,8($sp)
	lw	$31,52($sp)
	lw	$fp,48($sp)
	lw	$23,44($sp)
	lw	$22,40($sp)
	lw	$21,36($sp)
	lw	$20,32($sp)
	lw	$19,28($sp)
	lw	$18,24($sp)
	lw	$17,20($sp)
	lw	$16,16($sp)
	addu	$2,$2,$4
	.set	noreorder
	.set	nomacro
	jr	$31
	addiu	$sp,$sp,56
	.set	macro
	.set	reorder

	.end	saved_regs
	.size	saved_regs, .-saved_regs
	.section	.text.caller5,"ax",@progbits
	.align	2
	.globl	caller5
	.set	nomips16
	.set	nomicromips
	.ent	caller5
	.type	caller5, @function
caller5:
	.frame	$sp,0,$31		# vars= 0, regs= 0/0, args= 0, gp= 0
	.mask	0x00000000,0
	.fmask	0x00000000,0
	.set	noreorder
	.set	nomacro
	li	$8,55			# 0x37
	li	$7,44			# 0x2c
	li	$6,33			# 0x21
	li	$5,22			# 0x16
	j	ext5
	li	$4,11			# 0xb

	.set	macro
	.set	reorder
	.end	caller5
	.size	caller5, .-caller5
	.section	.text.caller6,"ax",@progbits
	.align	2
	.globl	caller6
	.set	nomips16
	.set	nomicromips
	.ent	caller6
	.type	caller6, @function
caller6:
	.frame	$sp,0,$31		# vars= 0, regs= 0/0, args= 0, gp= 0
	.mask	0x00000000,0
	.fmask	0x00000000,0
	.set	noreorder
	.set	nomacro
	li	$9,66			# 0x42
	li	$8,55			# 0x37
	li	$7,44			# 0x2c
	li	$6,33			# 0x21
	li	$5,22			# 0x16
	j	ext6
	li	$4,11			# 0xb

	.set	macro
	.set	reorder
	.end	caller6
	.size	caller6, .-caller6
	.section	.text.caller7,"ax",@progbits
	.align	2
	.globl	caller7
	.set	nomips16
	.set	nomicromips
	.ent	caller7
	.type	caller7, @function
caller7:
	.frame	$sp,0,$31		# vars= 0, regs= 0/0, args= 0, gp= 0
	.mask	0x00000000,0
	.fmask	0x00000000,0
	.set	noreorder
	.set	nomacro
	li	$10,77			# 0x4d
	li	$9,66			# 0x42
	li	$8,55			# 0x37
	li	$7,44			# 0x2c
	li	$6,33			# 0x21
	li	$5,22			# 0x16
	j	ext7
	li	$4,11			# 0xb

	.set	macro
	.set	reorder
	.end	caller7
	.size	caller7, .-caller7
	.section	.text.caller8,"ax",@progbits
	.align	2
	.globl	caller8
	.set	nomips16
	.set	nomicromips
	.ent	caller8
	.type	caller8, @function
caller8:
	.frame	$sp,0,$31		# vars= 0, regs= 0/0, args= 0, gp= 0
	.mask	0x00000000,0
	.fmask	0x00000000,0
	.set	noreorder
	.set	nomacro
	li	$11,88			# 0x58
	li	$10,77			# 0x4d
	li	$9,66			# 0x42
	li	$8,55			# 0x37
	li	$7,44			# 0x2c
	li	$6,33			# 0x21
	li	$5,22			# 0x16
	j	ext8
	li	$4,11			# 0xb

	.set	macro
	.set	reorder
	.end	caller8
	.size	caller8, .-caller8
	.ident	"GCC: (GNU) 15.2.0"
