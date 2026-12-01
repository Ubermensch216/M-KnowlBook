using System.Security.Cryptography;
using System.Text;

namespace KnowlBook.Core;

public static class Text
{
    public static float Dot(float[] a, float[] b)
    {
        if (a.Length != b.Length) return 0;
        int i = 0;
        float s = 0;
        if (System.Numerics.Vector.IsHardwareAccelerated && a.Length >= System.Numerics.Vector<float>.Count)
        {
            var acc = System.Numerics.Vector<float>.Zero;
            int w = System.Numerics.Vector<float>.Count;
            for (; i <= a.Length - w; i += w) acc += new System.Numerics.Vector<float>(a, i) * new System.Numerics.Vector<float>(b, i);
            s = System.Numerics.Vector.Dot(acc, System.Numerics.Vector<float>.One);
        }
        for (; i < a.Length; i++) s += a[i] * b[i];
        return s;
    }

    /// <summary>Character bigrams, used when no embedding model is available (Korean has no spaces between many word parts).</summary>
    public static HashSet<string> Bigrams(string text)
    {
        var t = new string(text.Where(c => !char.IsWhiteSpace(c) && !char.IsPunctuation(c)).ToArray()).ToLowerInvariant();
        var set = new HashSet<string>();
        for (int i = 0; i + 1 < t.Length; i++) set.Add(t.Substring(i, 2));
        return set;
    }

    public static double Jaccard(HashSet<string> a, HashSet<string> b)
    {
        if (a.Count == 0 || b.Count == 0) return 0;
        int inter = a.Count(b.Contains);
        return (double)inter / (a.Count + b.Count - inter);
    }

    public static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];

    public static string Short(string s, int n) => s.Length <= n ? s : s[..(n - 1)] + "…";
}
