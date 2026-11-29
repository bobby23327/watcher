internal static class OffshoreSeed
{
    internal static ulong FromLayout(string revision)
    {
        const ulong offset = 14695981039346656037UL;
        const ulong prime = 1099511628211UL;
        ulong hash = offset;
        foreach (char character in revision) hash = unchecked((hash ^ character) * prime);
        return Mix(hash);
    }

    internal static ulong Mix(ulong value)
    {
        value = unchecked(value + 0x9e3779b97f4a7c15UL);
        value = unchecked((value ^ (value >> 30)) * 0xbf58476d1ce4e5b9UL);
        value = unchecked((value ^ (value >> 27)) * 0x94d049bb133111ebUL);
        return value ^ (value >> 31);
    }

    internal static ulong Next(ref ulong state) => state = Mix(state);
    internal static float Unit(ref ulong state) => (Next(ref state) >> 40) * (1f / (1 << 24));
}
