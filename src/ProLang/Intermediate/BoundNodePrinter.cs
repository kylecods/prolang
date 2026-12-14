using System.CodeDom.Compiler;

using ProLang.Symbols;
using ProLang.Syntax;
using ProLang.Text;

namespace ProLang.Intermediate
{
    internal static class BoundNodePrinter
    {

        #region Public Methods

        public static void WriteTo(this BoundNode node, TextWriter writer)
        {
            if (writer is IndentedTextWriter iw)
            {
                WriteTo(node, iw);
            }
            else
            {
                WriteTo(node, new IndentedTextWriter(writer));
            }
        }

        public static void WriteTo(this BoundNode node, IndentedTextWriter writer)
        {
            switch (node.Kind)
            {
                case BoundNodeKind.BlockStatement:
                    WriteBlockStatement((BoundBlockStatement)node, writer);
                    break;
                case BoundNodeKind.VariableDeclaration:
                    WriteVariableDeclaration((BoundVariableDeclaration)node, writer);
                    break;
                case BoundNodeKind.IfStatement:
                    WriteIfStatement((BoundIfStatement)node, writer);
                    break;
                case BoundNodeKind.WhileStatement:
                    WriteWhileStatement((BoundWhileStatement)node, writer);
                    break;
                case BoundNodeKind.ForStatement:
                    WriteForStatement((BoundForStatement)node, writer);
                    break;
                case BoundNodeKind.LabelStatement:
                    WriteLabelStatement((BoundLabelStatement)node, writer);
                    break;
                case BoundNodeKind.GotoStatement:
                    WriteGotoStatement((BoundGotoStatement)node, writer);
                    break;
                case BoundNodeKind.ConditionalGotoStatement:
                    WriteConditionalGotoStatement((BoundConditionalGotoStatement)node, writer);
                    break;
                case BoundNodeKind.ReturnStatement:
                    WriteReturnStatement((BoundReturnStatement)node, writer);
                    break;
                case BoundNodeKind.AsmStatement:
                    writer.WriteKeyword("asm ");
                    writer.WritePunctuation("{ ");
                    writer.WriteString(string.Join("; ", ((BoundAsmStatement)node).Instructions));
                    writer.WritePunctuation(" }");
                    writer.WriteLine();
                    break;
                case BoundNodeKind.ExpressionStatement:
                    WriteExpressionStatement((BoundExpressionStatement)node, writer);
                    break;
                case BoundNodeKind.BoundErrorExpression:
                    WriteErrorExpression((BoundErrorExpression)node, writer);
                    break;
                case BoundNodeKind.BoundLiteralExpression:
                    WriteLiteralExpression((BoundLiteralExpression)node, writer);
                    break;
                case BoundNodeKind.BoundNullExpression:
                    writer.WriteKeyword("null");
                    break;
                case BoundNodeKind.BoundVariableExpression:
                    WriteVariableExpression((BoundVariableExpression)node, writer);
                    break;
                case BoundNodeKind.BoundUnaryExpression:
                    WriteUnaryExpression((BoundUnaryExpression)node, writer);
                    break;
                case BoundNodeKind.BoundBinaryExpression:
                    WriteBinaryExpression((BoundBinaryExpression)node, writer);
                    break;
                case BoundNodeKind.BoundAssignmentExpression:
                    WriteAssignmentExpression((BoundAssignmentExpression)node, writer);
                    break;

                case BoundNodeKind.BoundCallExpression:
                    WriteCallExpression((BoundCallExpression)node, writer);
                    break;
                case BoundNodeKind.BoundConversionExpression:
                    WriteConversionExpression((BoundConversionExpression)node, writer);
                    break;
                case BoundNodeKind.BoundArrayExpression:
                    WriteArrayExpression((BoundArrayExpression)node, writer);
                    break;
                case BoundNodeKind.BoundMapExpression:
                    WriteMapExpression((BoundMapExpression)node, writer);
                    break;
                case BoundNodeKind.BoundIndexExpression:
                    WriteIndexExpression((BoundIndexExpression)node, writer);
                    break;
                case BoundNodeKind.BoundIndexAssignmentExpression:
                    WriteIndexAssignmentExpression((BoundIndexAssignmentExpression)node, writer);
                    break;
                case BoundNodeKind.BoundCastExpression:
                    WriteCastExpression((BoundCastExpression)node, writer);
                    break;
                case BoundNodeKind.BoundStructCreationExpression:
                    WriteStructCreationExpression((BoundStructCreationExpression)node, writer);
                    break;
                case BoundNodeKind.BoundFieldAccessExpression:
                    WriteFieldAccessExpression((BoundFieldAccessExpression)node, writer);
                    break;
                case BoundNodeKind.BoundFieldAssignmentExpression:
                    WriteFieldAssignmentExpression((BoundFieldAssignmentExpression)node, writer);
                    break;
                case BoundNodeKind.BoundArrayNewExpression:
                    writer.WritePunctuation($"array_new({((BoundArrayNewExpression)node).ElementType})");
                    break;
                case BoundNodeKind.BoundSliceAllocExpression:
                    writer.WritePunctuation($"slice_alloc<{((BoundSliceAllocExpression)node).ElementType}>(");
                    ((BoundSliceAllocExpression)node).SizeExpression.WriteTo(writer);
                    writer.WritePunctuation(")");
                    break;
                case BoundNodeKind.BoundArrayRepeatExpression:
                    WriteArrayRepeatExpression((BoundArrayRepeatExpression)node, writer);
                    break;
                case BoundNodeKind.BoundSliceExpression:
                    WriteSliceExpression((BoundSliceExpression)node, writer);
                    break;
                case BoundNodeKind.BoundLengthExpression:
                    ((BoundLengthExpression)node).Target.WriteTo(writer);
                    writer.WritePunctuation(".len");
                    break;
                case BoundNodeKind.BoundHashExpression:
                    writer.WritePunctuation("prolang_hash(");
                    ((BoundHashExpression)node).Operand.WriteTo(writer);
                    writer.WritePunctuation(")");
                    break;
                case BoundNodeKind.BoundAddressOfExpression:
                    BoundAddressOfExpression addrOf = (BoundAddressOfExpression)node;
                    writer.WritePunctuation(addrOf.PointerType.IsMutable ? "&mut " : "&");
                    addrOf.Operand.WriteTo(writer);
                    break;
                case BoundNodeKind.BoundDereferenceExpression:
                    ((BoundDereferenceExpression)node).Operand.WriteTo(writer);
                    writer.WritePunctuation(".*");
                    break;
                case BoundNodeKind.BoundDereferenceAssignmentExpression:
                    BoundDereferenceAssignmentExpression derefAssign = (BoundDereferenceAssignmentExpression)node;
                    derefAssign.Pointer.WriteTo(writer);
                    writer.WritePunctuation(".* = ");
                    derefAssign.Value.WriteTo(writer);
                    break;
                case BoundNodeKind.BoundPointerArithmeticExpression:
                    BoundPointerArithmeticExpression ptrArith = (BoundPointerArithmeticExpression)node;
                    ptrArith.Pointer.WriteTo(writer);
                    writer.WritePunctuation(ptrArith.IsSubtract ? " - " : " + ");
                    ptrArith.Offset.WriteTo(writer);
                    break;
                case BoundNodeKind.BoundAllegrexIntrinsicExpression:
                    BoundAllegrexIntrinsicExpression allegrex = (BoundAllegrexIntrinsicExpression)node;
                    writer.WriteIdentifier(allegrex.IntrinsicName);
                    writer.WritePunctuation("(");
                    for (int i = 0; i < allegrex.Arguments.Length; i++)
                    {
                        if (i > 0)
                        {
                            writer.WritePunctuation(", ");
                        }
                        allegrex.Arguments[i].WriteTo(writer);
                    }
                    writer.WritePunctuation(")");
                    break;
                default:
                    throw new Exception($"Unexpected node {node.Kind}");
            }
        }

        #endregion

        #region Private Methods

        private static void WriteArrayExpression(BoundArrayExpression node, IndentedTextWriter writer)
        {
            writer.WritePunctuation("[");
            bool isFirst = true;
            foreach (BoundExpression element in node.Elements)
            {
                if (isFirst)
                {
                    isFirst = false;
                }
                else
                {
                    writer.WritePunctuation(", ");
                }

                element.WriteTo(writer);
            }
            writer.WritePunctuation("]");
        }

        private static void WriteArrayRepeatExpression(BoundArrayRepeatExpression node, IndentedTextWriter writer)
        {
            writer.WritePunctuation("[");
            node.Value.WriteTo(writer);
            writer.WritePunctuation("; ");
            writer.WriteNumber(node.Count.ToString());
            writer.WritePunctuation("]");
        }

        private static void WriteSliceExpression(BoundSliceExpression node, IndentedTextWriter writer)
        {
            node.Target.WriteTo(writer);
            writer.WritePunctuation("[");
            node.Start?.WriteTo(writer);
            writer.WritePunctuation("..");
            node.End?.WriteTo(writer);
            writer.WritePunctuation("]");
        }

        private static void WriteAssignmentExpression(BoundAssignmentExpression node, IndentedTextWriter writer)
        {
            writer.WriteIdentifier(node.Variable.Name);
            writer.WritePunctuation(" = ");
            node.Expression.WriteTo(writer);
        }

        private static void WriteBinaryExpression(BoundBinaryExpression node, IndentedTextWriter writer)
        {
            string op = SyntaxFacts.GetText(node.Op.SyntaxKind) ?? string.Empty;
            int precedence = node.Op.SyntaxKind.GetBinaryOperatorPrecedence();

            writer.WriteNestedExpression(precedence, node.Left);

            writer.Write(" ");
            writer.WritePunctuation(op);
            writer.Write(" ");
            writer.WriteNestedExpression(precedence, node.Right);
        }

        private static void WriteBlockStatement(BoundBlockStatement node, IndentedTextWriter writer)
        {
            writer.WritePunctuation("{");
            writer.WriteLine();
            writer.Indent++;

            foreach (BoundStatement s in node.Statements)
            {
                s.WriteTo(writer);
            }

            writer.Indent--;
            writer.WritePunctuation("}");
            writer.WriteLine();
        }

        private static void WriteCallExpression(BoundCallExpression node, IndentedTextWriter writer)
        {
            writer.WriteIdentifier(node.Function.Name);
            writer.WritePunctuation("(");

            bool isFirst = true;

            foreach (BoundExpression argument in node.Arguments)
            {
                if (isFirst)
                {
                    isFirst = false;
                }
                else
                {
                    writer.WritePunctuation(", ");
                }

                argument.WriteTo(writer);
            }

            writer.WritePunctuation(")");
        }

        private static void WriteCastExpression(BoundCastExpression node, IndentedTextWriter writer)
        {
            node.Expression.WriteTo(writer);
            writer.Write(" ");
            writer.WriteKeyword("as");
            writer.Write(" ");
            writer.WriteIdentifier(node.TargetType.Name);
        }

        private static void WriteConditionalGotoStatement(BoundConditionalGotoStatement node, IndentedTextWriter writer)
        {
            writer.WriteKeyword("goto ");
            writer.WriteIdentifier(node.BoundLabel.Name);
            writer.WriteKeyword(node.JumpIfTrue ? " if " : " unless ");
            node.Condition.WriteTo(writer);
            writer.WriteLine();
        }

        private static void WriteConversionExpression(BoundConversionExpression node, IndentedTextWriter writer)
        {
            writer.WriteIdentifier(node.Type.Name);

            writer.WritePunctuation("(");
            node.Expression.WriteTo(writer);
            writer.WritePunctuation(")");
        }

        private static void WriteErrorExpression(BoundErrorExpression node, IndentedTextWriter writer)
        {
            writer.WriteKeyword("?");
        }

        private static void WriteExpressionStatement(BoundExpressionStatement node, IndentedTextWriter writer)
        {
            node.Expression.WriteTo(writer);
            writer.WriteLine();
        }

        private static void WriteFieldAccessExpression(BoundFieldAccessExpression node, IndentedTextWriter writer)
        {
            node.Expression.WriteTo(writer);
            writer.WritePunctuation(".");
            writer.WriteIdentifier(node.FieldName);
        }

        private static void WriteFieldAssignmentExpression(BoundFieldAssignmentExpression node, IndentedTextWriter writer)
        {
            node.Expression.WriteTo(writer);
            writer.WritePunctuation(".");
            writer.WriteIdentifier(node.FieldName);
            writer.WritePunctuation(" = ");
            node.Value.WriteTo(writer);
        }

        private static void WriteForStatement(BoundForStatement node, IndentedTextWriter writer)
        {
            writer.WriteKeyword("for");
            writer.WritePunctuation("(");
            writer.WriteIdentifier(node.Variable.Name);
            writer.WritePunctuation("=");
            node.LowerBound.WriteTo(writer);
            writer.WriteKeyword("to");
            node.UpperBound.WriteTo(writer);
            writer.WritePunctuation(")");
            writer.WriteLine();
            writer.WriteNestedStatement(node.Body);

        }

        private static void WriteGotoStatement(BoundGotoStatement node, IndentedTextWriter writer)
        {
            writer.WriteKeyword("goto ");
            writer.WriteIdentifier(node.BoundLabel.Name);
            writer.WriteLine();
        }

        private static void WriteIfStatement(BoundIfStatement node, IndentedTextWriter writer)
        {
            writer.WriteKeyword("if");
            writer.WritePunctuation("(");
            node.Condition.WriteTo(writer);
            writer.WritePunctuation(")");
            writer.WriteLine();
            writer.WritePunctuation("{");
            writer.Indent++;
            writer.WriteNestedStatement(node.Body);
            writer.Indent--;
            writer.WritePunctuation("}");
            writer.WriteLine();

            if (node.ElseStatement is not null)
            {
                writer.WriteKeyword("else");
                writer.WriteLine();
                writer.WritePunctuation("{");
                writer.Indent++;
                writer.WriteNestedStatement(node.ElseStatement);
                writer.Indent--;
                writer.WritePunctuation("}");
                writer.WriteLine();
            }
        }

        private static void WriteIndexAssignmentExpression(BoundIndexAssignmentExpression node, IndentedTextWriter writer)
        {
            node.LHS.WriteTo(writer);
            writer.WritePunctuation("[");
            node.Index.WriteTo(writer);
            writer.WritePunctuation("] = ");
            node.RHS.WriteTo(writer);
        }

        private static void WriteIndexExpression(BoundIndexExpression node, IndentedTextWriter writer)
        {
            node.Expression.WriteTo(writer);
            writer.WritePunctuation("[");
            node.Index.WriteTo(writer);
            writer.WritePunctuation("]");
        }

        private static void WriteLabelStatement(BoundLabelStatement node, IndentedTextWriter writer)
        {
            bool unIndent = writer.Indent > 0;
            if (unIndent)
            {
                writer.Indent--;
            }
            writer.WritePunctuation(node.BoundLabel.Name);
            writer.WritePunctuation(":");
            writer.WriteLine();

            if (unIndent)
            {
                writer.Indent++;
            }
        }

        private static void WriteLiteralExpression(BoundLiteralExpression node, IndentedTextWriter writer)
        {
            string? value = node.Value.ToString();

            if (node.Type == TypeSymbol.Bool)
            {
                writer.WriteKeyword(value!);
            }
            else if (node.Type == TypeSymbol.Int)
            {
                writer.WriteNumber(value!);
            }
            else if (node.Type == TypeSymbol.String)
            {
                value = "\"" + value!.Replace("\"", "\"\"") + "\"";
                writer.WriteString(value);
            }
            else
            {
                throw new Exception($"Unexpected type {node.Type}");
            }
        }

        private static void WriteMapExpression(BoundMapExpression node, IndentedTextWriter writer)
        {
            writer.WritePunctuation("{");
            bool isFirst = true;
            foreach ((BoundExpression Key, BoundExpression Value) entry in node.Entries)
            {
                if (isFirst)
                {
                    isFirst = false;
                }
                else
                {
                    writer.WritePunctuation(", ");
                }

                entry.Key.WriteTo(writer);
                writer.WritePunctuation(": ");
                entry.Value.WriteTo(writer);
            }
            writer.WritePunctuation("}");
        }

        private static void WriteNestedExpression(this IndentedTextWriter writer, int parentPrecedence,
            BoundExpression expression)
        {
            if (expression is BoundUnaryExpression unary)
            {
                writer.WriteNestedExpression(parentPrecedence, SyntaxFacts.GetUnaryOperatorPrecedence(unary.Op.SyntaxKind), unary);
            }
            else if (expression is BoundBinaryExpression binary)
            {
                writer.WriteNestedExpression(parentPrecedence, SyntaxFacts.GetBinaryOperatorPrecedence(binary.Op.SyntaxKind), binary);

            }
            else
            {
                expression.WriteTo(writer);
            }
        }

        private static void WriteNestedExpression(this IndentedTextWriter writer, int parentPrecedence,
            int currentPrecedence, BoundExpression expression)
        {
            bool needsParenthesis = parentPrecedence >= currentPrecedence;

            if (needsParenthesis)
            {
                writer.WritePunctuation("(");
            }

            expression.WriteTo(writer);

            if (needsParenthesis)
            {
                writer.WritePunctuation(")");
            }
        }

        private static void WriteNestedStatement(this IndentedTextWriter writer, BoundStatement node)
        {
            bool needsIndentation = !(node is BoundBlockStatement);

            if (needsIndentation)
            {
                writer.Indent++;
            }

            node.WriteTo(writer);

            if (needsIndentation)
            {
                writer.Indent--;
            }
        }

        private static void WriteReturnStatement(BoundReturnStatement node, IndentedTextWriter writer)
        {
            writer.WriteKeyword("return");

            if (node.Expression is not null)
            {
                writer.Write(" ");
                node.Expression.WriteTo(writer);
            }
            writer.WriteLine();
        }

        private static void WriteStructCreationExpression(BoundStructCreationExpression node, IndentedTextWriter writer)
        {
            writer.WriteIdentifier(node.StructType.Name);
            writer.WritePunctuation(" { ");
            System.Collections.Immutable.ImmutableArray<StructField> fields = node.StructType.Fields;
            for (int i = 0; i < node.FieldValues.Length; i++)
            {
                if (i > 0)
                {
                    writer.WritePunctuation(", ");
                }

                if (i < fields.Length)
                {
                    writer.WriteIdentifier(fields[i].Name);
                    writer.WritePunctuation(": ");
                }
                node.FieldValues[i].WriteTo(writer);
            }
            writer.WritePunctuation(" }");
        }

        private static void WriteUnaryExpression(BoundUnaryExpression node, IndentedTextWriter writer)
        {
            string op = SyntaxFacts.GetText(node.Op.SyntaxKind) ?? string.Empty;
            int precedence = node.Op.SyntaxKind.GetUnaryOperatorPrecedence();

            writer.WritePunctuation(op);
            writer.WriteNestedExpression(precedence, node.Operand);
        }

        private static void WriteVariableDeclaration(BoundVariableDeclaration node, IndentedTextWriter writer)
        {
            writer.WriteKeyword("let ");
            writer.WriteIdentifier(node.Variable.Name);
            writer.WritePunctuation(" = ");
            node.Initializer.WriteTo(writer);
            writer.WriteLine();
        }

        private static void WriteVariableExpression(BoundVariableExpression node, IndentedTextWriter writer)
        {
            writer.WriteIdentifier(node.Variable.Name);
        }

        private static void WriteWhileStatement(BoundWhileStatement node, IndentedTextWriter writer)
        {
            writer.WriteKeyword("while");
            writer.WritePunctuation("(");
            node.Condition.WriteTo(writer);
            writer.WritePunctuation(")");
            writer.WriteLine();
            writer.WritePunctuation("{");
            writer.Indent++;
            writer.WriteNestedStatement(node.Body);
            writer.Indent--;
            writer.WritePunctuation("}");
            writer.WriteLine();
        }

        #endregion

    }
}
