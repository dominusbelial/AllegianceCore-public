// Scalar operations adapted from MonoGame v3.8.5.1 Matrix.cs / Vector3.cs / Graphics/Viewport.cs.
// Copyright (C) MonoGame Foundation, Inc; The Mono.Xna Team.
// Microsoft Public License: see docs/licenses/MonoGame-command-projection.txt.
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
namespace Allegiance.ClientCore.MonoGame.Rendering;

// Keep the desktop operation order at the command-position wire boundary. KNI's
// Unproject rounds the inverse differently (including a nonzero height at XY=0).
internal static class CommandPointerProjection
{
    public static Vector3 Unproject(Vector3 source, Matrix projection, Matrix view, Viewport viewport)
    {
        Multiply(ref view, ref projection, out var combined);
        Invert(ref combined, out var matrix);
        source.X = (((source.X - viewport.X) / viewport.Width) * 2f) - 1f;
        source.Y = -((((source.Y - viewport.Y) / viewport.Height) * 2f) - 1f);
        source.Z = (source.Z - viewport.MinDepth) / (viewport.MaxDepth - viewport.MinDepth);
        var vector = new Vector3(
            (source.X * matrix.M11) + (source.Y * matrix.M21) + (source.Z * matrix.M31) + matrix.M41,
            (source.X * matrix.M12) + (source.Y * matrix.M22) + (source.Z * matrix.M32) + matrix.M42,
            (source.X * matrix.M13) + (source.Y * matrix.M23) + (source.Z * matrix.M33) + matrix.M43);
        float a = (((source.X * matrix.M14) + (source.Y * matrix.M24)) + (source.Z * matrix.M34)) + matrix.M44;
        float epsilon = a - 1f;
        if (!(epsilon >= -float.Epsilon && epsilon <= float.Epsilon))
        { vector.X /= a; vector.Y /= a; vector.Z /= a; }
        return vector;
    }
    private static void Multiply(ref Matrix matrix1, ref Matrix matrix2, out Matrix result)
    {
        var m11 = (((matrix1.M11 * matrix2.M11) + (matrix1.M12 * matrix2.M21)) + (matrix1.M13 * matrix2.M31)) + (matrix1.M14 * matrix2.M41);
        var m12 = (((matrix1.M11 * matrix2.M12) + (matrix1.M12 * matrix2.M22)) + (matrix1.M13 * matrix2.M32)) + (matrix1.M14 * matrix2.M42);
        var m13 = (((matrix1.M11 * matrix2.M13) + (matrix1.M12 * matrix2.M23)) + (matrix1.M13 * matrix2.M33)) + (matrix1.M14 * matrix2.M43);
        var m14 = (((matrix1.M11 * matrix2.M14) + (matrix1.M12 * matrix2.M24)) + (matrix1.M13 * matrix2.M34)) + (matrix1.M14 * matrix2.M44);
        var m21 = (((matrix1.M21 * matrix2.M11) + (matrix1.M22 * matrix2.M21)) + (matrix1.M23 * matrix2.M31)) + (matrix1.M24 * matrix2.M41);
        var m22 = (((matrix1.M21 * matrix2.M12) + (matrix1.M22 * matrix2.M22)) + (matrix1.M23 * matrix2.M32)) + (matrix1.M24 * matrix2.M42);
        var m23 = (((matrix1.M21 * matrix2.M13) + (matrix1.M22 * matrix2.M23)) + (matrix1.M23 * matrix2.M33)) + (matrix1.M24 * matrix2.M43);
        var m24 = (((matrix1.M21 * matrix2.M14) + (matrix1.M22 * matrix2.M24)) + (matrix1.M23 * matrix2.M34)) + (matrix1.M24 * matrix2.M44);
        var m31 = (((matrix1.M31 * matrix2.M11) + (matrix1.M32 * matrix2.M21)) + (matrix1.M33 * matrix2.M31)) + (matrix1.M34 * matrix2.M41);
        var m32 = (((matrix1.M31 * matrix2.M12) + (matrix1.M32 * matrix2.M22)) + (matrix1.M33 * matrix2.M32)) + (matrix1.M34 * matrix2.M42);
        var m33 = (((matrix1.M31 * matrix2.M13) + (matrix1.M32 * matrix2.M23)) + (matrix1.M33 * matrix2.M33)) + (matrix1.M34 * matrix2.M43);
        var m34 = (((matrix1.M31 * matrix2.M14) + (matrix1.M32 * matrix2.M24)) + (matrix1.M33 * matrix2.M34)) + (matrix1.M34 * matrix2.M44);
        var m41 = (((matrix1.M41 * matrix2.M11) + (matrix1.M42 * matrix2.M21)) + (matrix1.M43 * matrix2.M31)) + (matrix1.M44 * matrix2.M41);
        var m42 = (((matrix1.M41 * matrix2.M12) + (matrix1.M42 * matrix2.M22)) + (matrix1.M43 * matrix2.M32)) + (matrix1.M44 * matrix2.M42);
        var m43 = (((matrix1.M41 * matrix2.M13) + (matrix1.M42 * matrix2.M23)) + (matrix1.M43 * matrix2.M33)) + (matrix1.M44 * matrix2.M43);
        var m44 = (((matrix1.M41 * matrix2.M14) + (matrix1.M42 * matrix2.M24)) + (matrix1.M43 * matrix2.M34)) + (matrix1.M44 * matrix2.M44);
        result.M11 = m11;
        result.M12 = m12;
        result.M13 = m13;
        result.M14 = m14;
        result.M21 = m21;
        result.M22 = m22;
        result.M23 = m23;
        result.M24 = m24;
        result.M31 = m31;
        result.M32 = m32;
        result.M33 = m33;
        result.M34 = m34;
        result.M41 = m41;
        result.M42 = m42;
        result.M43 = m43;
        result.M44 = m44;
    }
    private static void Invert(ref Matrix matrix, out Matrix result)
    {
        float num1 = matrix.M11;
        float num2 = matrix.M12;
        float num3 = matrix.M13;
        float num4 = matrix.M14;
        float num5 = matrix.M21;
        float num6 = matrix.M22;
        float num7 = matrix.M23;
        float num8 = matrix.M24;
        float num9 = matrix.M31;
        float num10 = matrix.M32;
        float num11 = matrix.M33;
        float num12 = matrix.M34;
        float num13 = matrix.M41;
        float num14 = matrix.M42;
        float num15 = matrix.M43;
        float num16 = matrix.M44;
        float num17 = (float) ((double) num11 * (double) num16 - (double) num12 * (double) num15);
        float num18 = (float) ((double) num10 * (double) num16 - (double) num12 * (double) num14);
        float num19 = (float) ((double) num10 * (double) num15 - (double) num11 * (double) num14);
        float num20 = (float) ((double) num9 * (double) num16 - (double) num12 * (double) num13);
        float num21 = (float) ((double) num9 * (double) num15 - (double) num11 * (double) num13);
        float num22 = (float) ((double) num9 * (double) num14 - (double) num10 * (double) num13);
        float num23 = (float) ((double) num6 * (double) num17 - (double) num7 * (double) num18 + (double) num8 * (double) num19);
        float num24 = (float) -((double) num5 * (double) num17 - (double) num7 * (double) num20 + (double) num8 * (double) num21);
        float num25 = (float) ((double) num5 * (double) num18 - (double) num6 * (double) num20 + (double) num8 * (double) num22);
        float num26 = (float) -((double) num5 * (double) num19 - (double) num6 * (double) num21 + (double) num7 * (double) num22);
        float num27 = (float) (1.0 / ((double) num1 * (double) num23 + (double) num2 * (double) num24 + (double) num3 * (double) num25 + (double) num4 * (double) num26));

        result.M11 = num23 * num27;
        result.M21 = num24 * num27;
        result.M31 = num25 * num27;
        result.M41 = num26 * num27;
        result.M12 = (float) -((double) num2 * (double) num17 - (double) num3 * (double) num18 + (double) num4 * (double) num19) * num27;
        result.M22 = (float) ((double) num1 * (double) num17 - (double) num3 * (double) num20 + (double) num4 * (double) num21) * num27;
        result.M32 = (float) -((double) num1 * (double) num18 - (double) num2 * (double) num20 + (double) num4 * (double) num22) * num27;
        result.M42 = (float) ((double) num1 * (double) num19 - (double) num2 * (double) num21 + (double) num3 * (double) num22) * num27;
        float num28 = (float) ((double) num7 * (double) num16 - (double) num8 * (double) num15);
        float num29 = (float) ((double) num6 * (double) num16 - (double) num8 * (double) num14);
        float num30 = (float) ((double) num6 * (double) num15 - (double) num7 * (double) num14);
        float num31 = (float) ((double) num5 * (double) num16 - (double) num8 * (double) num13);
        float num32 = (float) ((double) num5 * (double) num15 - (double) num7 * (double) num13);
        float num33 = (float) ((double) num5 * (double) num14 - (double) num6 * (double) num13);
        result.M13 = (float) ((double) num2 * (double) num28 - (double) num3 * (double) num29 + (double) num4 * (double) num30) * num27;
        result.M23 = (float) -((double) num1 * (double) num28 - (double) num3 * (double) num31 + (double) num4 * (double) num32) * num27;
        result.M33 = (float) ((double) num1 * (double) num29 - (double) num2 * (double) num31 + (double) num4 * (double) num33) * num27;
        result.M43 = (float) -((double) num1 * (double) num30 - (double) num2 * (double) num32 + (double) num3 * (double) num33) * num27;
        float num34 = (float) ((double) num7 * (double) num12 - (double) num8 * (double) num11);
        float num35 = (float) ((double) num6 * (double) num12 - (double) num8 * (double) num10);
        float num36 = (float) ((double) num6 * (double) num11 - (double) num7 * (double) num10);
        float num37 = (float) ((double) num5 * (double) num12 - (double) num8 * (double) num9);
        float num38 = (float) ((double) num5 * (double) num11 - (double) num7 * (double) num9);
        float num39 = (float) ((double) num5 * (double) num10 - (double) num6 * (double) num9);
        result.M14 = (float) -((double) num2 * (double) num34 - (double) num3 * (double) num35 + (double) num4 * (double) num36) * num27;
        result.M24 = (float) ((double) num1 * (double) num34 - (double) num3 * (double) num37 + (double) num4 * (double) num38) * num27;
        result.M34 = (float) -((double) num1 * (double) num35 - (double) num2 * (double) num37 + (double) num4 * (double) num39) * num27;
        result.M44 = (float) ((double) num1 * (double) num36 - (double) num2 * (double) num38 + (double) num3 * (double) num39) * num27;
    }
}
