using ProLang.Symbols;
using ProLang.Syntax;

namespace ProLang.Intermediate
{
    internal sealed class ControlFlowGraph
    {

        #region Properties

        public List<BasicBlock> Blocks { get; }

        public List<BasicBlockBranch> Branches { get; }

        public BasicBlock End { get; }

        public BasicBlock Start { get; }

        #endregion

        #region Constructors

        private ControlFlowGraph(BasicBlock start, BasicBlock end, List<BasicBlock> blocks, List<BasicBlockBranch> branches)
        {
            Start = start;
            End = end;
            Blocks = blocks;
            Branches = branches;
        }

        #endregion

        #region Public Methods

        public static bool AllPathsReturn(BoundBlockStatement body)
        {
            ControlFlowGraph graph = Create(body);
            foreach (BasicBlockBranch branch in graph.End.Incoming)
            {
                BoundStatement lastStatement = branch.From.Statements.Last();

                if (lastStatement.Kind != BoundNodeKind.ReturnStatement)
                {
                    return false;
                }
            }

            return true;
        }

        public static ControlFlowGraph Create(BoundBlockStatement body)
        {
            BasicBlockBuilder basicBlockBuilder = new BasicBlockBuilder();
            List<BasicBlock> blocks = basicBlockBuilder.Build(body);

            GraphBuilder graphBuilder = new GraphBuilder();

            return graphBuilder.Build(blocks);
        }

        public void WriteTo(TextWriter writer)
        {
            string Quote(string text)
            {
                return "\"" + text.Replace("\"", "\\\"") + "\"";
            }

            writer.WriteLine("digraph G {");

            Dictionary<BasicBlock, string> blockIds = new Dictionary<BasicBlock, string>();

            for (int i = 0; i < Blocks.Count; i++)
            {
                string id = $"N{i}";
                blockIds.Add(Blocks[i], id);
            }

            foreach (BasicBlock block in Blocks)
            {
                string id = blockIds[block];
                string label = Quote(block.ToString().Replace(Environment.NewLine, "\\l"));
                writer.WriteLine($"     {id} [label = {label} shape = box]");
            }

            foreach (BasicBlockBranch branch in Branches)
            {
                string fromId = blockIds[branch.From];
                string toId = blockIds[branch.To];
                string label = Quote(branch.ToString());

                writer.WriteLine($"     {fromId} -> {toId} [label = {label}]");

                writer.WriteLine("}");
            }
        }

        #endregion

        #region Nested Types

        public sealed class BasicBlock
        {

            #region Properties

            public List<BasicBlockBranch> Incoming { get; } = new();

            public bool IsEnd { get; }

            public bool IsStart { get; }

            public List<BasicBlockBranch> Outgoing { get; } = new();

            public List<BoundStatement> Statements { get; } = new();

            #endregion

            #region Constructors

            public BasicBlock() { }

            public BasicBlock(bool isStart)
            {
                IsStart = isStart;
                IsEnd = !isStart;
            }

            #endregion

            #region Public Methods

            public override string ToString()
            {
                if (IsStart)
                {
                    return "<Start>";
                }

                if (IsEnd)
                {
                    return "<End>";
                }

                using (StringWriter writer = new StringWriter())
                {
                    foreach (BoundStatement statement in Statements)
                    {
                        statement.WriteTo(writer);
                    }

                    return writer.ToString();
                }
            }

            #endregion

        }

        public sealed class BasicBlockBranch
        {

            #region Properties

            public BoundExpression? Condition { get; }

            public BasicBlock From { get; }

            public BasicBlock To { get; }

            #endregion

            #region Constructors

            public BasicBlockBranch(BasicBlock from, BasicBlock to, BoundExpression? condition)
            {
                From = from;
                To = to;
                Condition = condition;
            }

            #endregion

            #region Public Methods

            public override string ToString()
            {
                if (Condition is null)
                {
                    return string.Empty;
                }

                return Condition.ToString();
            }

            #endregion

        }

        public sealed class BasicBlockBuilder
        {

            #region Fields

            private readonly List<BasicBlock> _blocks = new();

            private readonly List<BoundStatement> _statements = new();

            #endregion

            #region Public Methods

            public List<BasicBlock> Build(BoundBlockStatement block)
            {
                foreach (BoundStatement statement in block.Statements)
                {
                    switch (statement.Kind)
                    {
                        case BoundNodeKind.LabelStatement:
                            StartBlock();
                            _statements.Add(statement);
                            break;
                        case BoundNodeKind.GotoStatement:
                        case BoundNodeKind.ConditionalGotoStatement:
                        case BoundNodeKind.ReturnStatement:
                            _statements.Add(statement);
                            StartBlock();
                            break;
                        case BoundNodeKind.VariableDeclaration:
                        case BoundNodeKind.ExpressionStatement:
                        case BoundNodeKind.AsmStatement:
                            _statements.Add(statement);
                            break;
                        default:
                            throw new Exception($"Unexpected statement: {statement.Kind}");
                    }
                }

                EndBlock();

                return _blocks.ToList();
            }

            #endregion

            #region Private Methods

            private void EndBlock()
            {
                if (_statements.Count > 0)
                {
                    BasicBlock block = new BasicBlock();
                    block.Statements.AddRange(_statements);
                    _blocks.Add(block);
                    _statements.Clear();
                }
            }

            private void StartBlock()
            {
                EndBlock();
            }

            #endregion

        }

        private sealed class GraphBuilder
        {

            #region Fields

            private readonly Dictionary<BoundLabel, BasicBlock> _blockFromLabel = new();

            private readonly Dictionary<BoundStatement, BasicBlock> _blockFromStatement = new();

            private readonly List<BasicBlockBranch> _branches = new();

            private readonly BasicBlock _end = new(false);

            private readonly BasicBlock _start = new(true);

            #endregion

            #region Public Methods

            public ControlFlowGraph Build(List<BasicBlock> blocks)
            {
                if (!blocks.Any())
                {
                    Connect(_start, _end);
                }
                else
                {
                    Connect(_start, blocks.First());
                }

                foreach (BasicBlock block in blocks)
                {
                    foreach (BoundStatement statement in block.Statements)
                    {
                        _blockFromStatement.Add(statement, block);
                        if (statement is BoundLabelStatement labelStatement)
                        {
                            _blockFromLabel.Add(labelStatement.BoundLabel, block);
                        }
                    }
                }


                for (int i = 0; i < blocks.Count; i++)
                {
                    BasicBlock current = blocks[i];
                    BasicBlock next = i == blocks.Count - 1 ? _end : blocks[i + 1];

                    foreach (BoundStatement statement in current.Statements)
                    {
                        bool isLastStatementInBlock = statement == current.Statements.Last();

                        switch (statement.Kind)
                        {
                            case BoundNodeKind.GotoStatement:
                                BoundGotoStatement gs = (BoundGotoStatement)statement;
                                BasicBlock toBlock = _blockFromLabel[gs.BoundLabel];
                                Connect(current, toBlock);
                                break;
                            case BoundNodeKind.ConditionalGotoStatement:
                                BoundConditionalGotoStatement cgs = (BoundConditionalGotoStatement)statement;
                                BasicBlock thenBlock = _blockFromLabel[cgs.BoundLabel];
                                BasicBlock elseBlock = next;
                                BoundExpression negatedCondition = Negate(cgs.Condition);
                                BoundExpression thenCondition = cgs.JumpIfTrue ? cgs.Condition : negatedCondition;
                                BoundExpression elseCondition = cgs.JumpIfTrue ? negatedCondition : cgs.Condition;

                                Connect(current, thenBlock, thenCondition);
                                Connect(current, elseBlock, elseCondition);
                                break;
                            case BoundNodeKind.ReturnStatement:
                                Connect(current, _end);
                                break;
                            case BoundNodeKind.VariableDeclaration:
                            case BoundNodeKind.LabelStatement:
                            case BoundNodeKind.ExpressionStatement:
                            case BoundNodeKind.AsmStatement:
                                if (isLastStatementInBlock)
                                {
                                    Connect(current, next);
                                }
                                break;
                            default:
                                throw new Exception($"Unexpected statement: {statement.Kind}");
                        }
                    }
                }
            ScanAgain:
                foreach (BasicBlock block in blocks)
                {
                    if (!block.Incoming.Any())
                    {
                        RemoveBlock(blocks, block);
                        goto ScanAgain;
                    }
                }

                blocks.Insert(0, _start);
                blocks.Add(_end);

                return new ControlFlowGraph(_start, _end, blocks, _branches);
            }

            #endregion

            #region Private Methods

            private void Connect(BasicBlock from, BasicBlock to, BoundExpression? condition = null)
            {
                if (condition is BoundLiteralExpression l)
                {
                    bool value = (bool)l.Value;
                    if (value)
                    {
                        condition = null;
                    }
                    else
                    {
                        return;
                    }

                }

                BasicBlockBranch branch = new BasicBlockBranch(from, to, condition);
                from.Outgoing.Add(branch);
                to.Incoming.Add(branch);
                _branches.Add(branch);
            }

            private BoundExpression Negate(BoundExpression condition)
            {
                if (condition is BoundLiteralExpression literal)
                {
                    bool value = (bool)literal.Value;
                    return new BoundLiteralExpression(!value);
                }

                BoundUnaryOperator? op = BoundUnaryOperator.Bind(SyntaxKind.BangToken, TypeSymbol.Bool);

                return new BoundUnaryExpression(op!, condition);
            }

            private void RemoveBlock(List<BasicBlock> blocks, BasicBlock block)
            {
                foreach (BasicBlockBranch branch in block.Incoming)
                {
                    branch.From.Outgoing.Remove(branch);
                    _branches.Remove(branch);
                }

                foreach (BasicBlockBranch branch in block.Outgoing)
                {
                    branch.To.Incoming.Remove(branch);
                    _branches.Remove(branch);
                }

                blocks.Remove(block);
            }

            #endregion

        }

        #endregion

    }
}
