using System.Runtime.InteropServices;

namespace StArray.ModManager.UnityEngine;

// Blittable float-based Unity layouts. No reference to an application's UnityEngine.dll.
[StructLayout(LayoutKind.Sequential)]
public struct Vector2(float x, float y)
{ public float x = x, y = y; public readonly System.Numerics.Vector2 ToNumerics() => new(x, y); }
[StructLayout(LayoutKind.Sequential)]
public struct Vector3(float x, float y, float z)
{ public float x = x, y = y, z = z; public readonly System.Numerics.Vector3 ToNumerics() => new(x, y, z); }
[StructLayout(LayoutKind.Sequential)]
public struct Vector4(float x, float y, float z, float w)
{ public float x = x, y = y, z = z, w = w; }
[StructLayout(LayoutKind.Sequential)]
public struct Quaternion(float x, float y, float z, float w)
{ public float x = x, y = y, z = z, w = w; public static Quaternion Identity => new(0, 0, 0, 1); }
[StructLayout(LayoutKind.Sequential)]
public struct Color(float r, float g, float b, float a = 1)
{ public float r = r, g = g, b = b, a = a; }
[StructLayout(LayoutKind.Sequential)]
public struct Rect(float x, float y, float width, float height)
{ public float x = x, y = y, width = width, height = height; }
[StructLayout(LayoutKind.Sequential)]
public struct Bounds(Vector3 center, Vector3 extents)
{ public Vector3 center = center, extents = extents; }
/// <summary>Unity's column-major field order; this is not System.Numerics.Matrix4x4's memory order.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct Matrix4x4
{
    public float m00, m10, m20, m30;
    public float m01, m11, m21, m31;
    public float m02, m12, m22, m32;
    public float m03, m13, m23, m33;
}
