using System;

namespace ProLang.Runtime
{
    /// <summary>
    /// Bounds-checked contiguous view over a backing array segment, backing ProLang's Silk-style
    /// <c>[T]</c> and <c>mut [T]</c> slices on .NET.
    /// </summary>
    /// <typeparam name="T">Element type of the slice.</typeparam>
    /// <remarks>
    /// Implemented as an ordinary <see langword="readonly struct"/> (not a <see langword="ref struct"/>)
    /// so slices can be stored in structs, classes, locals, parameters, and return values with zero
    /// reflection and full Native AOT compatibility.
    /// </remarks>
    public readonly struct Slice<T>
    {

        #region Fields

        private readonly T[]? _array;

        private readonly int _length;

        private readonly int _offset;

        #endregion

        #region Properties

        /// <summary>Number of elements visible through this slice.</summary>
        public int Length => _length;

        #endregion

        #region Constructors

        /// <summary>
        /// Creates a slice viewing <paramref name="length"/> elements starting at <paramref name="offset"/>
        /// in <paramref name="array"/>.
        /// </summary>
        /// <param name="array">Backing array.</param>
        /// <param name="offset">Zero-based starting index in <paramref name="array"/>.</param>
        /// <param name="length">Number of elements in the view.</param>
        public Slice(T[] array, int offset, int length)
        {
            ArgumentNullException.ThrowIfNull(array);
            if ((uint)offset > (uint)array.Length || (uint)length > (uint)(array.Length - offset))
            {
                throw new ArgumentOutOfRangeException(nameof(offset), "Slice range exceeds array bounds.");
            }

            _array = array;
            _offset = offset;
            _length = length;
        }

        #endregion

        #region Public Methods

        /// <summary>
        /// Returns a read-only span over the active segment of this slice without copying.
        /// </summary>
        public ReadOnlySpan<T> AsReadOnlySpan()
        {
            return _array is null || _length == 0
                ? ReadOnlySpan<T>.Empty
                : _array.AsSpan(_offset, _length);
        }

        /// <summary>
        /// Returns a fresh <typeparamref name="T"/> array of <paramref name="length"/> elements copied from
        /// <paramref name="source"/>, preserving value semantics for fixed arrays <c>[T; N]</c>.
        /// </summary>
        /// <param name="source">Source backing array, or <see langword="null"/> for default-initialized storage.</param>
        /// <param name="length">Exact fixed array length.</param>
        public static T[] CloneFixed(T[]? source, int length)
        {
            T[] copy = new T[length];
            if (source is not null && length > 0)
            {
                int count = source.Length < length ? source.Length : length;
                Array.Copy(source, 0, copy, 0, count);
            }

            return copy;
        }

        /// <summary>Creates a slice viewing the entire <paramref name="array"/>.</summary>
        /// <param name="array">Backing array.</param>
        public static Slice<T> FromArray(T[]? array)
        {
            if (array is null || array.Length == 0)
            {
                return default;
            }

            return new Slice<T>(array, 0, array.Length);
        }

        /// <summary>Creates a slice viewing <c>array[start..]</c>.</summary>
        /// <param name="array">Backing array.</param>
        /// <param name="start">Inclusive start index.</param>
        public static Slice<T> FromArrayFrom(T[]? array, int start)
        {
            int arrayLength = array?.Length ?? 0;

            return FromArrayRange(array, start, arrayLength);
        }

        /// <summary>Creates a slice viewing <c>array[start..end]</c>.</summary>
        /// <param name="array">Backing array.</param>
        /// <param name="start">Inclusive start index.</param>
        /// <param name="end">Exclusive end index.</param>
        public static Slice<T> FromArrayRange(T[]? array, int start, int end)
        {
            int arrayLength = array?.Length ?? 0;
            if (start < 0 || end < start || end > arrayLength)
            {
                throw new ArgumentOutOfRangeException(nameof(start), $"Slice range [{start}..{end}] is out of bounds for length {arrayLength}.");
            }

            int length = end - start;
            if (length == 0 || array is null)
            {
                return default;
            }

            return new Slice<T>(array, start, length);
        }

        /// <summary>Creates a slice viewing <c>array[..end]</c>.</summary>
        /// <param name="array">Backing array.</param>
        /// <param name="end">Exclusive end index.</param>
        public static Slice<T> FromArrayTo(T[]? array, int end)
        {
            return FromArrayRange(array, 0, end);
        }

        /// <summary>Reads the element at <paramref name="index"/> from <paramref name="slice"/> with bounds checking.</summary>
        /// <param name="slice">Slice to index.</param>
        /// <param name="index">Zero-based element index.</param>
        public static T Get(Slice<T> slice, int index)
        {
            if ((uint)index >= (uint)slice._length || slice._array is null)
            {
                throw new IndexOutOfRangeException($"Index {index} is out of bounds for slice of length {slice._length}.");
            }

            return slice._array[slice._offset + index];
        }

        /// <summary>Returns the length of <paramref name="slice"/>.</summary>
        /// <param name="slice">Slice whose length to read.</param>
        public static int GetLength(Slice<T> slice)
        {
            return slice._length;
        }

        /// <summary>Returns a managed reference to the element at <paramref name="index"/> for in-place struct field mutation.</summary>
        /// <param name="slice">Slice to index.</param>
        /// <param name="index">Zero-based element index.</param>
        public static ref T GetRef(Slice<T> slice, int index)
        {
            if ((uint)index >= (uint)slice._length || slice._array is null)
            {
                throw new IndexOutOfRangeException($"Index {index} is out of bounds for slice of length {slice._length}.");
            }

            return ref slice._array[slice._offset + index];
        }

        /// <summary>Creates a new fixed array of <paramref name="count"/> elements filled with <paramref name="value"/>.</summary>
        /// <param name="value">Initial value for every element.</param>
        /// <param name="count">Number of elements.</param>
        public static T[] Repeat(T value, int count)
        {
            T[] result = new T[count];
            Array.Fill(result, value);

            return result;
        }

        /// <summary>Writes <paramref name="value"/> to <paramref name="slice"/> at <paramref name="index"/> with bounds checking.</summary>
        /// <param name="slice">Mutable slice to write.</param>
        /// <param name="index">Zero-based element index.</param>
        /// <param name="value">Value to store.</param>
        public static void Set(Slice<T> slice, int index, T value)
        {
            if ((uint)index >= (uint)slice._length || slice._array is null)
            {
                throw new IndexOutOfRangeException($"Index {index} is out of bounds for slice of length {slice._length}.");
            }

            slice._array[slice._offset + index] = value;
        }

        /// <summary>Creates a sub-slice <c>slice[start..end]</c> with bounds checking.</summary>
        /// <param name="slice">Source slice.</param>
        /// <param name="start">Inclusive start index relative to <paramref name="slice"/>.</param>
        /// <param name="end">Exclusive end index relative to <paramref name="slice"/>.</param>
        public static Slice<T> SubSlice(Slice<T> slice, int start, int end)
        {
            if (start < 0 || end < start || end > slice._length)
            {
                throw new ArgumentOutOfRangeException(nameof(start), $"Slice range [{start}..{end}] is out of bounds for length {slice._length}.");
            }

            int length = end - start;
            if (length == 0 || slice._array is null)
            {
                return default;
            }

            return new Slice<T>(slice._array, slice._offset + start, length);
        }

        /// <summary>Creates a sub-slice <c>slice[start..]</c> with bounds checking.</summary>
        /// <param name="slice">Source slice.</param>
        /// <param name="start">Inclusive start index relative to <paramref name="slice"/>.</param>
        public static Slice<T> SubSliceFrom(Slice<T> slice, int start)
        {
            return SubSlice(slice, start, slice._length);
        }

        /// <summary>Creates a sub-slice <c>slice[..end]</c> with bounds checking.</summary>
        /// <param name="slice">Source slice.</param>
        /// <param name="end">Exclusive end index relative to <paramref name="slice"/>.</param>
        public static Slice<T> SubSliceTo(Slice<T> slice, int end)
        {
            return SubSlice(slice, 0, end);
        }

        #endregion

    }
}
