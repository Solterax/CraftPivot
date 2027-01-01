// Adapted from extrant/SirenCraft 9321befe. MIT license in LICENSE.txt.
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using PivotModel.Core;

namespace PivotModel.Solver;

/// <summary>Discounted success probability and estimated seconds to finish.</summary>
internal readonly record struct Estimate(float Value, float Seconds)
{
    public static Estimate operator +(Estimate a, Estimate b) => new(a.Value + b.Value, a.Seconds + b.Seconds);
    public static Estimate operator *(float p, Estimate a) => new(p * a.Value, p * a.Seconds);
}

/// <summary>Sparse inputs feed one wide and two narrow layers that predict success and remaining time.</summary>
internal sealed class ValueNet
{
    public const int Wide = 256, Narrow = 32;
    private const uint Magic = 0x35564353; // "SCV5"

    /// <summary>Input table, wide bias, two hidden layers, then weights and biases for success and time.</summary>
    public readonly float[] P;
    public static readonly int Bias1 = Encoder.Size * Wide, Weight2 = Bias1 + Wide, Bias2 = Weight2 + Narrow * Wide,
        Weight3 = Bias2 + Narrow, Bias3 = Weight3 + Narrow * Narrow, Weight4 = Bias3 + Narrow, Bias4 = Weight4 + Narrow, Weight5 = Bias4 + 1, Bias5 = Weight5 + Narrow, Count = Bias5 + 1;
    /// <summary>Seconds represented by one unit of the time output.</summary>
    public const float TimeUnit = 75;
    /// <summary>Seconds per application of the time discount.</summary>
    public const float TimeStep = 2.5f;

    /// <summary>Multiply value by this factor every TimeStep seconds. Store it with the model to match training.</summary>
    public float TimeFactor = 0.9997f;
    /// <summary>For success probability p, multiply value by 1 - GambleCost * (1 - p).</summary>
    public float GambleCost;

    public ValueNet() => P = new float[Count];

    public ValueNet(ValueNet other) => (P, TimeFactor, GambleCost) = ((float[])other.P.Clone(), other.TimeFactor, other.GambleCost);

    public void Randomize(int seed)
    {
        var r = new Random(seed);
        void Fill(int from, int n, double scale) { for (var i = 0; i < n; i++) P[from + i] = (float)((r.NextDouble() * 2 - 1) * scale); }
        Fill(0, Encoder.Size * Wide, 0.3);
        Fill(Weight2, Narrow * Wide, Math.Sqrt(6.0 / Wide));
        Fill(Weight3, Narrow * Narrow, Math.Sqrt(6.0 / Narrow));
        Fill(Weight4, Narrow, 0.1);
        Fill(Weight5, Narrow, 0.1);
        P[Bias5] = 0.5f;
        P[Bias4] = -5; // Start pessimistically so maximum-value updates do not perpetuate optimistic estimates for unseen outcomes.
    }

    [ThreadStatic] private static float[]? _scratch;

    /// <summary>Precompute fixed inputs once and add only state-dependent features per evaluation.</summary>
    public float[] Prepare(CraftSpec s)
    {
        Span<int> index = stackalloc int[Encoder.MaxActive];
        Span<float> weight = stackalloc float[Encoder.MaxActive];
        var n = Encoder.EncodeCraft(s, index, weight);
        var start = P.AsSpan(Bias1, Wide).ToArray();
        for (var k = 0; k < n; k++) AddScaled(start, P.AsSpan(index[k] * Wide, Wide), weight[k]);
        return start;
    }

    public Estimate Evaluate(ReadOnlySpan<float> start, ReadOnlySpan<int> index, ReadOnlySpan<float> weight)
    {
        var x = (_scratch ??= new float[Wide + 2 * Narrow]).AsSpan();
        var h3 = x.Slice(Wide + Narrow, Narrow);
        var z = Logit(start, index, weight, x[..Wide], x.Slice(Wide, Narrow), h3);
        return new(Sigmoid(z), Math.Max(1, SecondsOf(h3) * TimeUnit));
    }

    /// <summary>Remaining duration in TimeUnit units from the last hidden layer produced by Logit.</summary>
    public float SecondsOf(ReadOnlySpan<float> h3) => P[Bias5] + Dot(h3, P.AsSpan(Weight5, Narrow));

    public static float Sigmoid(float z) => 1 / (1 + MathF.Exp(-z));

    /// <summary>Leave all three post-ReLU outputs in the supplied buffers for training.</summary>
    public float Logit(ReadOnlySpan<float> start, ReadOnlySpan<int> index, ReadOnlySpan<float> weight, Span<float> h1, Span<float> h2, Span<float> h3)
    {
        ReadOnlySpan<float> p = P;
        if (Vector256.IsHardwareAccelerated)
        {
            FirstLayer(start, index, weight, h1);
            SecondLayer(h1, h2);
        }
        else
        {
            start.CopyTo(h1);
            for (var k = 0; k < index.Length; k++)
                AddScaled(h1, p.Slice(index[k] * Wide, Wide), weight[k]);
            Relu(h1);
            for (var j = 0; j < Narrow; j++)
                h2[j] = MathF.Max(0, p[Bias2 + j] + Dot(h1, p.Slice(Weight2 + j * Wide, Wide)));
        }
        for (var j = 0; j < Narrow; j++)
            h3[j] = MathF.Max(0, p[Bias3 + j] + Dot(h2, p.Slice(Weight3 + j * Narrow, Narrow)));
        return p[Bias4] + Dot(h3, p.Slice(Weight4, Narrow));
    }

    // Interleave rows to reduce memory traffic while preserving AddScaled and Dot operation order.
    private void FirstLayer(ReadOnlySpan<float> start, ReadOnlySpan<int> index, ReadOnlySpan<float> weight, Span<float> h1)
    {
        if (start.Length < Wide || h1.Length < Wide || weight.Length < index.Length) throw new ArgumentException();
        foreach (var x in index) if ((uint)x >= (uint)Encoder.Size) throw new ArgumentOutOfRangeException(nameof(index));
        ref var s = ref MemoryMarshal.GetReference(start);
        ref var d = ref MemoryMarshal.GetReference(h1);
        ref var p = ref MemoryMarshal.GetArrayDataReference(P);
        if (Vector512.IsHardwareAccelerated)
        {
            for (nuint i = 0; i < Wide; i += 128)
            {
                var a0 = Vector512.LoadUnsafe(ref s, i); var a1 = Vector512.LoadUnsafe(ref s, i + 16); var a2 = Vector512.LoadUnsafe(ref s, i + 32); var a3 = Vector512.LoadUnsafe(ref s, i + 48);
                var a4 = Vector512.LoadUnsafe(ref s, i + 64); var a5 = Vector512.LoadUnsafe(ref s, i + 80); var a6 = Vector512.LoadUnsafe(ref s, i + 96); var a7 = Vector512.LoadUnsafe(ref s, i + 112);
                for (var k = 0; k < index.Length; k++)
                {
                    var w = Vector512.Create(weight[k]); var o = (nuint)(index[k] * Wide) + i;
                    a0 = Vector512.MultiplyAddEstimate(Vector512.LoadUnsafe(ref p, o), w, a0); a1 = Vector512.MultiplyAddEstimate(Vector512.LoadUnsafe(ref p, o + 16), w, a1);
                    a2 = Vector512.MultiplyAddEstimate(Vector512.LoadUnsafe(ref p, o + 32), w, a2); a3 = Vector512.MultiplyAddEstimate(Vector512.LoadUnsafe(ref p, o + 48), w, a3);
                    a4 = Vector512.MultiplyAddEstimate(Vector512.LoadUnsafe(ref p, o + 64), w, a4); a5 = Vector512.MultiplyAddEstimate(Vector512.LoadUnsafe(ref p, o + 80), w, a5);
                    a6 = Vector512.MultiplyAddEstimate(Vector512.LoadUnsafe(ref p, o + 96), w, a6); a7 = Vector512.MultiplyAddEstimate(Vector512.LoadUnsafe(ref p, o + 112), w, a7);
                }
                var z = Vector512<float>.Zero;
                Vector512.Max(a0, z).StoreUnsafe(ref d, i); Vector512.Max(a1, z).StoreUnsafe(ref d, i + 16); Vector512.Max(a2, z).StoreUnsafe(ref d, i + 32); Vector512.Max(a3, z).StoreUnsafe(ref d, i + 48);
                Vector512.Max(a4, z).StoreUnsafe(ref d, i + 64); Vector512.Max(a5, z).StoreUnsafe(ref d, i + 80); Vector512.Max(a6, z).StoreUnsafe(ref d, i + 96); Vector512.Max(a7, z).StoreUnsafe(ref d, i + 112);
            }
            return;
        }
        for (nuint i = 0; i < Wide; i += 64)
        {
            var a0 = Vector256.LoadUnsafe(ref s, i); var a1 = Vector256.LoadUnsafe(ref s, i + 8); var a2 = Vector256.LoadUnsafe(ref s, i + 16); var a3 = Vector256.LoadUnsafe(ref s, i + 24);
            var a4 = Vector256.LoadUnsafe(ref s, i + 32); var a5 = Vector256.LoadUnsafe(ref s, i + 40); var a6 = Vector256.LoadUnsafe(ref s, i + 48); var a7 = Vector256.LoadUnsafe(ref s, i + 56);
            for (var k = 0; k < index.Length; k++)
            {
                var w = Vector256.Create(weight[k]); var o = (nuint)(index[k] * Wide) + i;
                a0 = Vector256.MultiplyAddEstimate(Vector256.LoadUnsafe(ref p, o), w, a0); a1 = Vector256.MultiplyAddEstimate(Vector256.LoadUnsafe(ref p, o + 8), w, a1);
                a2 = Vector256.MultiplyAddEstimate(Vector256.LoadUnsafe(ref p, o + 16), w, a2); a3 = Vector256.MultiplyAddEstimate(Vector256.LoadUnsafe(ref p, o + 24), w, a3);
                a4 = Vector256.MultiplyAddEstimate(Vector256.LoadUnsafe(ref p, o + 32), w, a4); a5 = Vector256.MultiplyAddEstimate(Vector256.LoadUnsafe(ref p, o + 40), w, a5);
                a6 = Vector256.MultiplyAddEstimate(Vector256.LoadUnsafe(ref p, o + 48), w, a6); a7 = Vector256.MultiplyAddEstimate(Vector256.LoadUnsafe(ref p, o + 56), w, a7);
            }
            var z = Vector256<float>.Zero;
            Vector256.Max(a0, z).StoreUnsafe(ref d, i); Vector256.Max(a1, z).StoreUnsafe(ref d, i + 8); Vector256.Max(a2, z).StoreUnsafe(ref d, i + 16); Vector256.Max(a3, z).StoreUnsafe(ref d, i + 24);
            Vector256.Max(a4, z).StoreUnsafe(ref d, i + 32); Vector256.Max(a5, z).StoreUnsafe(ref d, i + 40); Vector256.Max(a6, z).StoreUnsafe(ref d, i + 48); Vector256.Max(a7, z).StoreUnsafe(ref d, i + 56);
        }
    }

    private void SecondLayer(ReadOnlySpan<float> h1, Span<float> h2)
    {
        if (h1.Length < Wide || h2.Length < Narrow) throw new ArgumentException();
        ref var x = ref MemoryMarshal.GetReference(h1);
        ref var p = ref MemoryMarshal.GetArrayDataReference(P);
        if (Vector512.IsHardwareAccelerated)
        {
            for (var j = 0; j < Narrow; j += 4)
            {
                Vector512<float> a0 = default, b0 = default, a1 = default, b1 = default, a2 = default, b2 = default, a3 = default, b3 = default;
                nuint r0 = (nuint)(Weight2 + j * Wide), r1 = r0 + Wide, r2 = r1 + Wide, r3 = r2 + Wide;
                for (nuint i = 0; i < Wide; i += 32)
                {
                    var u = Vector512.LoadUnsafe(ref x, i); var v = Vector512.LoadUnsafe(ref x, i + 16);
                    a0 = Vector512.MultiplyAddEstimate(u, Vector512.LoadUnsafe(ref p, r0 + i), a0); b0 = Vector512.MultiplyAddEstimate(v, Vector512.LoadUnsafe(ref p, r0 + i + 16), b0);
                    a1 = Vector512.MultiplyAddEstimate(u, Vector512.LoadUnsafe(ref p, r1 + i), a1); b1 = Vector512.MultiplyAddEstimate(v, Vector512.LoadUnsafe(ref p, r1 + i + 16), b1);
                    a2 = Vector512.MultiplyAddEstimate(u, Vector512.LoadUnsafe(ref p, r2 + i), a2); b2 = Vector512.MultiplyAddEstimate(v, Vector512.LoadUnsafe(ref p, r2 + i + 16), b2);
                    a3 = Vector512.MultiplyAddEstimate(u, Vector512.LoadUnsafe(ref p, r3 + i), a3); b3 = Vector512.MultiplyAddEstimate(v, Vector512.LoadUnsafe(ref p, r3 + i + 16), b3);
                }
                h2[j] = MathF.Max(0, P[Bias2 + j] + Sum(a0, b0)); h2[j + 1] = MathF.Max(0, P[Bias2 + j + 1] + Sum(a1, b1));
                h2[j + 2] = MathF.Max(0, P[Bias2 + j + 2] + Sum(a2, b2)); h2[j + 3] = MathF.Max(0, P[Bias2 + j + 3] + Sum(a3, b3));
            }
            return;
        }
        for (var j = 0; j < Narrow; j += 2)
        {
            Vector256<float> a0 = default, a1 = default, a2 = default, a3 = default, b0 = default, b1 = default, b2 = default, b3 = default;
            nuint r0 = (nuint)(Weight2 + j * Wide), r1 = r0 + Wide;
            for (nuint i = 0; i < Wide; i += 32)
            {
                var u0 = Vector256.LoadUnsafe(ref x, i); var u1 = Vector256.LoadUnsafe(ref x, i + 8); var u2 = Vector256.LoadUnsafe(ref x, i + 16); var u3 = Vector256.LoadUnsafe(ref x, i + 24);
                a0 = Vector256.MultiplyAddEstimate(u0, Vector256.LoadUnsafe(ref p, r0 + i), a0); a1 = Vector256.MultiplyAddEstimate(u1, Vector256.LoadUnsafe(ref p, r0 + i + 8), a1);
                a2 = Vector256.MultiplyAddEstimate(u2, Vector256.LoadUnsafe(ref p, r0 + i + 16), a2); a3 = Vector256.MultiplyAddEstimate(u3, Vector256.LoadUnsafe(ref p, r0 + i + 24), a3);
                b0 = Vector256.MultiplyAddEstimate(u0, Vector256.LoadUnsafe(ref p, r1 + i), b0); b1 = Vector256.MultiplyAddEstimate(u1, Vector256.LoadUnsafe(ref p, r1 + i + 8), b1);
                b2 = Vector256.MultiplyAddEstimate(u2, Vector256.LoadUnsafe(ref p, r1 + i + 16), b2); b3 = Vector256.MultiplyAddEstimate(u3, Vector256.LoadUnsafe(ref p, r1 + i + 24), b3);
            }
            h2[j] = MathF.Max(0, P[Bias2 + j] + Vector256.Sum(a0 + a1 + (a2 + a3)));
            h2[j + 1] = MathF.Max(0, P[Bias2 + j + 1] + Vector256.Sum(b0 + b1 + (b2 + b3)));
        }
    }

    private static float Sum(Vector512<float> a, Vector512<float> b) => Vector256.Sum(a.GetLower() + a.GetUpper() + (b.GetLower() + b.GetUpper()));

    // Lengths are multiples of eight. Use native 128-bit vectors on WebAssembly to avoid 256-bit emulation.
    public static void AddScaled(Span<float> to, ReadOnlySpan<float> from, float by)
    {
        if (!Vector256.IsHardwareAccelerated)
        {
            ref var d = ref MemoryMarshal.GetReference(to);
            ref var g = ref MemoryMarshal.GetReference(from);
            var m = Vector128.Create(by);
            var n = (nuint)Math.Min(to.Length, from.Length);
            for (nuint i = 0; i + 8 <= n; i += 8)
            {
                (Vector128.LoadUnsafe(ref d, i) + Vector128.LoadUnsafe(ref g, i) * m).StoreUnsafe(ref d, i);
                (Vector128.LoadUnsafe(ref d, i + 4) + Vector128.LoadUnsafe(ref g, i + 4) * m).StoreUnsafe(ref d, i + 4);
            }
            return;
        }
        var t = MemoryMarshal.Cast<float, Vector256<float>>(to);
        var f = MemoryMarshal.Cast<float, Vector256<float>>(from);
        var b = Vector256.Create(by);
        for (var i = 0; i < t.Length && i < f.Length; i++)
            t[i] = Vector256.MultiplyAddEstimate(f[i], b, t[i]);
    }

    public static float Dot(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        if (!Vector256.IsHardwareAccelerated)
        {
            ref var p = ref MemoryMarshal.GetReference(a);
            ref var q = ref MemoryMarshal.GetReference(b);
            var n = (nuint)Math.Min(a.Length, b.Length);
            Vector128<float> t0 = default, t1 = default, t2 = default, t3 = default;
            for (nuint i = 0; i + 16 <= n; i += 16)
            {
                t0 += Vector128.LoadUnsafe(ref p, i) * Vector128.LoadUnsafe(ref q, i);
                t1 += Vector128.LoadUnsafe(ref p, i + 4) * Vector128.LoadUnsafe(ref q, i + 4);
                t2 += Vector128.LoadUnsafe(ref p, i + 8) * Vector128.LoadUnsafe(ref q, i + 8);
                t3 += Vector128.LoadUnsafe(ref p, i + 12) * Vector128.LoadUnsafe(ref q, i + 12);
            }
            return Vector128.Sum(t0 + t1 + (t2 + t3));
        }
        var x = MemoryMarshal.Cast<float, Vector256<float>>(a);
        var y = MemoryMarshal.Cast<float, Vector256<float>>(b);
        Vector256<float> s0 = default, s1 = default, s2 = default, s3 = default;
        for (var i = 0; i + 3 < x.Length && i + 3 < y.Length; i += 4)
        {
            s0 = Vector256.MultiplyAddEstimate(x[i], y[i], s0);
            s1 = Vector256.MultiplyAddEstimate(x[i + 1], y[i + 1], s1);
            s2 = Vector256.MultiplyAddEstimate(x[i + 2], y[i + 2], s2);
            s3 = Vector256.MultiplyAddEstimate(x[i + 3], y[i + 3], s3);
        }
        return Vector256.Sum(s0 + s1 + (s2 + s3));
    }

    private static void Relu(Span<float> v)
    {
        if (!Vector256.IsHardwareAccelerated)
        {
            ref var d = ref MemoryMarshal.GetReference(v);
            for (nuint i = 0; i + 4 <= (nuint)v.Length; i += 4) Vector128.Max(Vector128.LoadUnsafe(ref d, i), Vector128<float>.Zero).StoreUnsafe(ref d, i);
            return;
        }
        var x = MemoryMarshal.Cast<float, Vector256<float>>(v);
        for (var i = 0; i < x.Length; i++)
            x[i] = Vector256.Max(x[i], Vector256<float>.Zero);
    }

    public static ValueNet Load(Stream stream)
    {
        using var r = new BinaryReader(stream);
        var magic = r.ReadUInt32();
        if (magic != Magic || r.ReadInt32() != Wide || r.ReadInt32() != Narrow) throw new InvalidDataException($"expert.net requires a model trained for this network architecture.");
        var net = new ValueNet { TimeFactor = r.ReadSingle(), GambleCost = r.ReadSingle() };
        var stored = Enumerable.Range(0, r.ReadInt32()).Select(_ => (Name: r.ReadString(), Size: r.ReadInt32())).ToArray();
        foreach (var (name, size) in stored)
        {
            var rows = new float[size * Wide];
            r.BaseStream.ReadExactly(MemoryMarshal.AsBytes(rows.AsSpan()));
            var here = Encoder.Layout.FirstOrDefault(b => b.Name == name);
            rows.AsSpan(0, Math.Min(size, here.Size) * Wide).CopyTo(net.P.AsSpan(here.Offset * Wide));
        }
        // Copy later layers directly. Older models without a time output leave its weights at zero.
        var tail = MemoryMarshal.AsBytes(net.P.AsSpan(Bias1));
        if (r.BaseStream.ReadAtLeast(tail, tail.Length, false) < (Weight5 - Bias1) * sizeof(float)) throw new InvalidDataException($"Incomplete expert.net file.");
        return net;
    }
}
