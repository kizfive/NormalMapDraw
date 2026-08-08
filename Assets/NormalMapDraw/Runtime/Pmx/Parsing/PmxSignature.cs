using System;
using System.Security.Cryptography;
using UnityEngine;

namespace NormalMapDraw.Pmx.Parsing
{
    /// <summary>
    /// Deterministic per-material UV signature used to detect UV layout changes
    /// between a saved project and a re-loaded model. It hashes the material's
    /// identity, its surface range and the raw little-endian float bits of every
    /// UV0 pair so the value is stable across machines, cultures and Unity
    /// versions.
    /// </summary>
    internal static class PmxSignature
    {
        public static string ComputeUvSignature(
            int materialIndex,
            int surfaceStart,
            int surfaceCount,
            Vector2[] uv0,
            int[] indices)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] header = new byte[16];
                WriteInt32LittleEndian(header, 0, materialIndex);
                WriteInt32LittleEndian(header, 4, surfaceStart);
                WriteInt32LittleEndian(header, 8, surfaceCount);
                WriteInt32LittleEndian(header, 12, uv0.Length);
                sha.TransformBlock(header, 0, header.Length, null, 0);

                byte[] data = new byte[checked(uv0.Length * 8)];
                for (int i = 0; i < uv0.Length; i++)
                {
                    WriteSingleLittleEndian(data, i * 8, uv0[i].x);
                    WriteSingleLittleEndian(data, i * 8 + 4, uv0[i].y);
                }

                sha.TransformBlock(data, 0, data.Length, null, 0);
                byte[] topology = new byte[checked(indices.Length * 4)];
                for (int i = 0; i < indices.Length; i++)
                {
                    WriteInt32LittleEndian(topology, i * 4, indices[i]);
                }

                sha.TransformBlock(topology, 0, topology.Length, null, 0);
                sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                return PmxHex.Encode(sha.Hash);
            }
        }

        private static void WriteInt32LittleEndian(byte[] buffer, int offset, int value)
        {
            buffer[offset] = (byte)value;
            buffer[offset + 1] = (byte)(value >> 8);
            buffer[offset + 2] = (byte)(value >> 16);
            buffer[offset + 3] = (byte)(value >> 24);
        }

        private static void WriteSingleLittleEndian(byte[] buffer, int offset, float value)
        {
            WriteInt32LittleEndian(buffer, offset, BitConverter.SingleToInt32Bits(value));
        }
    }
}
