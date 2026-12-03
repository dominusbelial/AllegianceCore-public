namespace Allegiance.ClientCore.MonoGame.Rendering;

/// <summary>Walk a client dictionary without boxing its value enumerator on
/// every RAF. The fallback preserves support for shared bot-world table views.</summary>
internal readonly struct HudWorldValues<T>(IReadOnlyDictionary<short, T> source)
{
    public Enumerator GetEnumerator() => new(source);
    public struct Enumerator : IDisposable
    {
        private Dictionary<short, T>.ValueCollection.Enumerator _dictionary;
        private readonly IEnumerator<T>? _other;
        public Enumerator(IReadOnlyDictionary<short, T> source)
        {
            if (source is Dictionary<short, T> dictionary)
            { _dictionary = dictionary.Values.GetEnumerator(); _other = null; }
            else { _dictionary = default; _other = source.Values.GetEnumerator(); }
        }
        public T Current => _other is null ? _dictionary.Current : _other.Current;
        public bool MoveNext() => _other is null ? _dictionary.MoveNext() : _other.MoveNext();
        public void Dispose() { if (_other is null) _dictionary.Dispose(); else _other.Dispose(); }
    }
}
