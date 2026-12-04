using System.Collections;
using System.Collections.Immutable;

namespace ProLang.Syntax
{
    public abstract class SeparatedSyntaxList
    {

        #region Public Methods

        public abstract ImmutableArray<SyntaxNode> GetWithSeparators();

        #endregion

    }

    public sealed class SeparatedSyntaxList<T> : SeparatedSyntaxList, IEnumerable<T>
    where T : SyntaxNode
    {

        #region Fields

        private readonly ImmutableArray<SyntaxNode> _nodeAndSeparators;

        #endregion

        #region Properties

        public int Count => (_nodeAndSeparators.Length + 1) / 2;

        public T this[int index] => (T)_nodeAndSeparators[index * 2];

        #endregion

        #region Constructors

        public SeparatedSyntaxList(ImmutableArray<SyntaxNode> nodeAndSeparators)
        {
            _nodeAndSeparators = nodeAndSeparators;
        }

        #endregion

        #region Public Methods

        public IEnumerator<T> GetEnumerator()
        {
            for (int i = 0; i < Count; i++)
            {
                yield return this[i];
            }
        }

        public SyntaxNode? GetSeparator(int index)
        {
            if (index == Count - 1)
            {
                return null;
            }

            return _nodeAndSeparators[index * 2 + 1];
        }

        public override ImmutableArray<SyntaxNode> GetWithSeparators() => _nodeAndSeparators;

        #endregion

        #region Private Methods

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }

        #endregion

    }
}
