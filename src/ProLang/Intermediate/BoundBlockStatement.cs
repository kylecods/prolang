using System.Collections.Immutable;

namespace ProLang.Intermediate
{
    public sealed class BoundBlockStatement : BoundStatement
    {

        #region Properties

        public override BoundNodeKind Kind => BoundNodeKind.BlockStatement;

        public ImmutableArray<BoundStatement> Statements { get; }

        #endregion

        #region Constructors

        public BoundBlockStatement(ImmutableArray<BoundStatement> statements)
        {
            Statements = statements;
        }

        #endregion

    }
}
