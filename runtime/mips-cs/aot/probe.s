	.file	1 "probe.c"
	.section .mdebug.eabi32
	.previous
	.section .gcc_compiled_long32
	.previous
	.nan	legacy
	.module	singlefloat
	.module	nooddspreg
	.module	arch=allegrex
	.text
	.section	.text.probe_make,"ax",@progbits
	.align	2
	.globl	probe_make
	.set	nomips16
	.set	nomicromips
	.ent	probe_make
	.type	probe_make, @function
probe_make:
	.frame	$sp,8,$31		# vars= 8, regs= 0/0, args= 0, gp= 0
	.mask	0x00000000,0
	.fmask	0x00000000,0
	.set	noreorder
	.set	nomacro
	addiu	$sp,$sp,-8
	li	$2,1			# 0x1
	move	$3,$4
	jr	$31
	addiu	$sp,$sp,8

	.set	macro
	.set	reorder
	.end	probe_make
	.size	probe_make, .-probe_make
	.section	.text.probe_ref,"ax",@progbits
	.align	2
	.globl	probe_ref
	.set	nomips16
	.set	nomicromips
	.ent	probe_ref
	.type	probe_ref, @function
probe_ref:
	.frame	$sp,0,$31		# vars= 0, regs= 0/0, args= 0, gp= 0
	.mask	0x00000000,0
	.fmask	0x00000000,0
	.set	noreorder
	.set	nomacro
	addu	$5,$5,$6
	lbu	$3,0($5)
	lw	$2,8($4)
	jr	$31
	addu	$2,$3,$2

	.set	macro
	.set	reorder
	.end	probe_ref
	.size	probe_ref, .-probe_ref
	.section	.text.probe_call,"ax",@progbits
	.align	2
	.globl	probe_call
	.set	nomips16
	.set	nomicromips
	.ent	probe_call
	.type	probe_call, @function
probe_call:
	.frame	$sp,16,$31		# vars= 8, regs= 1/0, args= 0, gp= 0
	.mask	0x80000000,-4
	.fmask	0x00000000,0
	.set	noreorder
	.set	nomacro
	addiu	$sp,$sp,-16
	sw	$31,12($sp)
	jal	probe_external
	sw	$4,0($sp)

	lw	$4,0($sp)
	lw	$31,12($sp)
	addiu	$sp,$sp,16
	jr	$31
	addu	$2,$2,$4

	.set	macro
	.set	reorder
	.end	probe_call
	.size	probe_call, .-probe_call
	.globl	probe_offsets
	.section	.rodata.probe_offsets,"a"
	.align	2
	.type	probe_offsets, @object
	.size	probe_offsets, 212
probe_offsets:
	.word	0
	.word	4
	.word	0
	.word	4
	.word	8
	.word	12
	.word	16
	.word	20
	.word	24
	.word	28
	.word	32
	.word	36
	.word	0
	.word	4
	.word	8
	.word	0
	.word	4
	.word	8
	.word	12
	.word	16
	.word	20
	.word	24
	.word	28
	.word	32
	.word	36
	.word	40
	.word	44
	.word	48
	.word	52
	.word	0
	.word	4
	.word	8
	.word	12
	.word	16
	.word	20
	.word	0
	.word	4
	.word	8
	.word	12
	.word	16
	.word	20
	.word	24
	.word	0
	.word	4
	.word	8
	.word	12
	.word	16
	.word	20
	.word	24
	.word	28
	.word	32
	.word	36
	.word	40
	.globl	probe_sizes
	.section	.rodata.probe_sizes,"a"
	.align	2
	.type	probe_sizes, @object
	.size	probe_sizes, 36
probe_sizes:
	.word	8
	.word	40
	.word	12
	.word	56
	.word	24
	.word	32
	.word	48
	.word	16
	.word	0
	.globl	sce_newlib_heap_kb_size
	.section	.data.sce_newlib_heap_kb_size,"aw"
	.align	2
	.type	sce_newlib_heap_kb_size, @object
	.size	sce_newlib_heap_kb_size, 4
sce_newlib_heap_kb_size:
	.word	12288
	.globl	sce_newlib_stack_kb_size
	.section	.data.sce_newlib_stack_kb_size,"aw"
	.align	2
	.type	sce_newlib_stack_kb_size, @object
	.size	sce_newlib_stack_kb_size, 4
sce_newlib_stack_kb_size:
	.word	512
	.globl	sce_newlib_attribute
	.section	.data.sce_newlib_attribute,"aw"
	.align	2
	.type	sce_newlib_attribute, @object
	.size	sce_newlib_attribute, 4
sce_newlib_attribute:
	.word	-2147467264
	.globl	module_info
	.section	.rodata.sceModuleInfo,"a"
	.align	4
	.type	module_info, @object
	.size	module_info, 52
module_info:
	.half	0
	.ascii	"\001\000"
	.ascii	"ProLang MSIL\000"
	.space	14
	.byte	0
	.word	_gp
	.word	__lib_ent_top
	.word	__lib_ent_bottom
	.word	__lib_stub_top
	.word	__lib_stub_bottom
	.ident	"GCC: (GNU) 15.2.0"
