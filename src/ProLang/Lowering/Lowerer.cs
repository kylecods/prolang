using System.Collections.Immutable;

using ProLang.Intermediate;
using ProLang.Symbols;
using ProLang.Syntax;

namespace ProLang.Lowering
{
    internal sealed class Lowerer : BoundTreeRewriter
    {

        #region Fields

        private int _labelCount;

        #endregion

        #region Constructors

        private Lowerer() { }

        #endregion

        #region Public Methods

        public static BoundBlockStatement Lower(BoundStatement statement)
        {
            Lowerer lowerer = new Lowerer();

            BoundStatement result = lowerer.RewriteStatement(statement);

            return Flatten(result);
        }

        #endregion

        #region Protected Methods

        protected override BoundStatement RewriteForStatement(BoundForStatement node)
        {
            BoundVariableDeclaration variableDeclaration = new BoundVariableDeclaration(node.Variable, node.LowerBound);

            BoundVariableExpression variableExpression = new BoundVariableExpression(node.Variable);

            LocalVariableSymbol upperBoundSymbol = new LocalVariableSymbol("upperBound", true, TypeSymbol.Int);

            BoundVariableDeclaration upperBoundDeclaration = new BoundVariableDeclaration(upperBoundSymbol, node.UpperBound);

            BoundBinaryExpression condition = new BoundBinaryExpression(variableExpression,
                BoundBinaryOperator.Bind(SyntaxKind.LessThanEqualToken, TypeSymbol.Int, TypeSymbol.Int)!,
                new BoundVariableExpression(upperBoundSymbol)
            );
            BoundLabelStatement continueLabelStatement = new BoundLabelStatement(node.ContinueLabel);
            BoundExpressionStatement increment = new BoundExpressionStatement(
                new BoundAssignmentExpression(
                    node.Variable,
                    new BoundBinaryExpression(
                        variableExpression,
                        BoundBinaryOperator.Bind(SyntaxKind.PlusToken, TypeSymbol.Int, TypeSymbol.Int)!,
                        new BoundLiteralExpression(1)
                    )
                )
            );

            BoundBlockStatement whileBody = new BoundBlockStatement(ImmutableArray.Create(node.Body, continueLabelStatement, increment));

            BoundWhileStatement whileStatement = new BoundWhileStatement(condition, whileBody, node.BreakLabel, GenerateLabel());

            BoundBlockStatement result =
                new BoundBlockStatement(ImmutableArray.Create<BoundStatement>(variableDeclaration, upperBoundDeclaration, whileStatement));

            return RewriteStatement(result);
        }

        protected override BoundStatement RewriteIfStatement(BoundIfStatement node)
        {
            if (node.ElseIfStatement is not null)
            {
                // Convert elif to an if-else structure: if(cond) { body } else { elif(cond) { body } }
                // The elif might itself be followed by an else clause
                BoundLabel elseLabel = GenerateLabel();
                BoundLabel endLabel = GenerateLabel();

                BoundConditionalGotoStatement gotoFalse = new BoundConditionalGotoStatement(elseLabel, node.Condition, false);
                BoundGotoStatement gotoEndStatement = new BoundGotoStatement(endLabel);
                BoundLabelStatement elseLabelStatement = new BoundLabelStatement(elseLabel);
                BoundLabelStatement endLabelStatement = new BoundLabelStatement(endLabel);

                // Convert the BoundElIfStatement to a BoundIfStatement
                BoundElIfStatement elif = (BoundElIfStatement)node.ElseIfStatement;
                BoundStatement elifAsIf = new BoundIfStatement(elif.Condition, elif.Body, null, node.ElseStatement);
                // Recursively lower the converted if statement
                elifAsIf = RewriteIfStatement((BoundIfStatement)elifAsIf);

                BoundBlockStatement result = new BoundBlockStatement(ImmutableArray.Create<BoundStatement>(
                    gotoFalse,
                    node.Body,
                    gotoEndStatement,
                    elseLabelStatement,
                    elifAsIf,
                    endLabelStatement
                ));

                return RewriteStatement(result);
            }
            else if (node.ElseStatement is not null)
            {
                BoundLabel elseLabel = GenerateLabel();
                BoundLabel endLabel = GenerateLabel();

                BoundConditionalGotoStatement gotoFalse = new BoundConditionalGotoStatement(elseLabel, node.Condition, false);
                BoundGotoStatement gotoEndStatement = new BoundGotoStatement(endLabel);
                BoundLabelStatement elseLabelStatement = new BoundLabelStatement(elseLabel);
                BoundLabelStatement endLabelStatement = new BoundLabelStatement(endLabel);

                BoundBlockStatement result = new BoundBlockStatement(ImmutableArray.Create<BoundStatement>(
                    gotoFalse,
                    node.Body,
                    gotoEndStatement,
                    elseLabelStatement,
                    node.ElseStatement,
                    endLabelStatement
                ));

                return RewriteStatement(result);
            }
            else
            {
                BoundLabel endLabel = GenerateLabel();
                BoundConditionalGotoStatement gotoFalse = new BoundConditionalGotoStatement(endLabel, node.Condition, false);
                BoundLabelStatement endLabelStatement = new BoundLabelStatement(endLabel);

                BoundBlockStatement result =
                    new BoundBlockStatement(
                        ImmutableArray.Create(gotoFalse, node.Body, endLabelStatement));

                return RewriteStatement(result);
            }
        }

        protected override BoundStatement RewriteWhileStatement(BoundWhileStatement node)
        {
            BoundLabel bodyLabel = GenerateLabel();

            BoundGotoStatement gotoContinue = new BoundGotoStatement(node.ContinueLabel);
            BoundLabelStatement bodyLabelStatement = new BoundLabelStatement(bodyLabel);

            BoundLabelStatement continueLabelStatement = new BoundLabelStatement(node.ContinueLabel);
            BoundConditionalGotoStatement gotoTrue = new BoundConditionalGotoStatement(bodyLabel, node.Condition);
            BoundLabelStatement breakLabelStatement = new BoundLabelStatement(node.BreakLabel);

            BoundBlockStatement result = new BoundBlockStatement(ImmutableArray.Create<BoundStatement>(
                gotoContinue,
                bodyLabelStatement,
                node.Body,
                continueLabelStatement,
                gotoTrue,
                breakLabelStatement
            ));

            return RewriteStatement(result);
        }

        #endregion

        #region Private Methods

        private static BoundBlockStatement Flatten(BoundStatement statement)
        {
            ImmutableArray<BoundStatement>.Builder builder = ImmutableArray.CreateBuilder<BoundStatement>();

            Stack<BoundStatement> stack = new Stack<BoundStatement>();

            stack.Push(statement);

            while (stack.Count > 0)
            {
                BoundStatement current = stack.Pop();

                if (current is BoundBlockStatement block)
                {
                    foreach (BoundStatement s in block.Statements.Reverse())
                    {
                        stack.Push(s);
                    }
                }
                else
                {
                    builder.Add(current);
                }
            }

            return new BoundBlockStatement(builder.ToImmutable());
        }

        private BoundLabel GenerateLabel()
        {
            string name = $"Label{++_labelCount}";

            return new BoundLabel(name);
        }

        #endregion

    }
}
