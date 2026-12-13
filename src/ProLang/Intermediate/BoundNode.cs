using System.Reflection;

namespace ProLang.Intermediate
{
    public abstract class BoundNode
    {

        #region Properties

        public abstract BoundNodeKind Kind { get; }

        #endregion

        #region Public Methods

        public override string ToString()
        {
            using (StringWriter writer = new StringWriter())
            {
                this.WriteTo(writer);
                return writer.ToString();
            }
        }

        #endregion

    }
}
