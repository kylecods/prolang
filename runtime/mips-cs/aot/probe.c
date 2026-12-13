/* Generated from the portable C# core; do not edit. */
#include "host.h"
typedef struct Value Value;
struct Value {
int32_t Kind;
int32_t Data;
};
typedef struct HeapObject HeapObject;
struct HeapObject {
int32_t Type,Count,Kind,Marked,Permanent,Parent,ValueIndex,ArrayHandle;
Value* Values;
uint16_t* Chars;
};
typedef struct ByteReader ByteReader;
struct ByteReader {
int32_t Start,Length,Position;
};
typedef struct PeSection PeSection;
struct PeSection {
uint32_t Rva,RawOffset,RawSize;
};
typedef struct MethodSignature MethodSignature;
struct MethodSignature {
int32_t ParamCount,ReturnType,HasThis;
int32_t* ParamTypes;
};
typedef struct DecodedOp DecodedOp;
struct DecodedOp {
int32_t Code,Operand,Offset,StackDepth,MethodIndex,NativeId,ArgCount,ReturnsValue,Type,ResultType;
Value Literal;
};
typedef struct PlanOp PlanOp;
struct PlanOp {
int32_t Code,Operand,StackSlot,Offset,Flags,ColdIndex;
};
typedef struct ColdOp ColdOp;
struct ColdOp {
int32_t MethodIndex,NativeId,ArgCount,ReturnsValue,Type,ResultType;
Value Literal;
};
typedef struct MethodBody MethodBody;
struct MethodBody {
int32_t NameOffset;
int32_t Rva,SignatureIndex,ArgCount,ReturnType,LocalCount,MaxStack,OpCount;
int32_t* LocalTypes;
int32_t* ArgTypes;
Value* LocalDefaults;
DecodedOp* Ops;
PlanOp* Plan;
ColdOp* Cold;
};
#include <stddef.h>
const int probe_sizes[] = { sizeof(Value), sizeof(HeapObject), sizeof(ByteReader), sizeof(MethodBody), sizeof(PlanOp), sizeof(ColdOp), sizeof(DecodedOp), sizeof(pvm_array_header), offsetof(pvm_array_header,info.length) };
const int probe_offsets[] = { offsetof(Value,Kind),offsetof(Value,Data),offsetof(HeapObject,Type),offsetof(HeapObject,Count),offsetof(HeapObject,Kind),offsetof(HeapObject,Marked),offsetof(HeapObject,Permanent),offsetof(HeapObject,Parent),offsetof(HeapObject,ValueIndex),offsetof(HeapObject,ArrayHandle),offsetof(HeapObject,Values),offsetof(HeapObject,Chars),offsetof(ByteReader,Start),offsetof(ByteReader,Length),offsetof(ByteReader,Position),offsetof(MethodBody,NameOffset),offsetof(MethodBody,Rva),offsetof(MethodBody,SignatureIndex),offsetof(MethodBody,ArgCount),offsetof(MethodBody,ReturnType),offsetof(MethodBody,LocalCount),offsetof(MethodBody,MaxStack),offsetof(MethodBody,OpCount),offsetof(MethodBody,LocalTypes),offsetof(MethodBody,ArgTypes),offsetof(MethodBody,LocalDefaults),offsetof(MethodBody,Ops),offsetof(MethodBody,Plan),offsetof(MethodBody,Cold),offsetof(PlanOp,Code),offsetof(PlanOp,Operand),offsetof(PlanOp,StackSlot),offsetof(PlanOp,Offset),offsetof(PlanOp,Flags),offsetof(PlanOp,ColdIndex),offsetof(ColdOp,MethodIndex),offsetof(ColdOp,NativeId),offsetof(ColdOp,ArgCount),offsetof(ColdOp,ReturnsValue),offsetof(ColdOp,Type),offsetof(ColdOp,ResultType),offsetof(ColdOp,Literal),offsetof(DecodedOp,Code),offsetof(DecodedOp,Operand),offsetof(DecodedOp,Offset),offsetof(DecodedOp,StackDepth),offsetof(DecodedOp,MethodIndex),offsetof(DecodedOp,NativeId),offsetof(DecodedOp,ArgCount),offsetof(DecodedOp,ReturnsValue),offsetof(DecodedOp,Type),offsetof(DecodedOp,ResultType),offsetof(DecodedOp,Literal) };
__attribute__((noinline)) Value probe_make(int x) { Value v = {1,x}; return v; }
__attribute__((noinline)) int probe_ref(ByteReader *r, unsigned char *a, int index) { return r->Position + a[index]; }
extern int probe_external(int,int,int,int,int,int);
__attribute__((noinline)) int probe_call(int a,int b,int c,int d,int e,int f) { return probe_external(a,b,c,d,e,f) + a; }
