if (-not ('WatcherTools.ShaderCacheContainer' -as [type])) {
    Add-Type -TypeDefinition @'
using System;

namespace WatcherTools
{
    public static class ShaderCacheContainer
    {
        // RenderingShaderContainer v2 / RenderingShaderContainerD3D12 v1 in Godot 4.7.2.
        private const int ContainerAndReflectionSize = 96;
        private const int BindingSetSize = 16;
        private const int BindingSize = 44;
        private const int SpecializationSize = 40;
        private const int ShaderHeaderSize = 16;
        private const int FooterSize = 8;
        private const int MaxUniformSets = 16;
        private const int MaxShaderCodeBytes = 64 * 1024 * 1024;
        private const int SpecializationPatchBits = 40;
        private static readonly uint[] StageIds = { 0, 1, 4 }; // Vertex, fragment, compute.

        public static Func<byte[], int, int, bool> D3D12VariantValidator { get { return IsD3D12Variant; } }

        private static bool Skip(ref long cursor, long size, long end)
        {
            if (size > end - cursor) return false;
            cursor += size;
            return true;
        }

        private static uint Read(byte[] bytes, long offset) { return BitConverter.ToUInt32(bytes, (int)offset); }
        private static long AlignedSize(uint size) { return ((long)size + 3) & ~3L; }

        public static bool IsD3D12Variant(byte[] bytes, int offset, int length)
        {
            if (offset < 0 || length < ContainerAndReflectionSize || length > bytes.Length - offset ||
                Read(bytes, offset) != 0x43535247 || Read(bytes, offset + 4) != 2 ||
                Read(bytes, offset + 8) != 0x43443344 || Read(bytes, offset + 12) != 1) return false;

            uint shaders = Read(bytes, offset + 16);
            uint specializations = Read(bytes, offset + 32);
            uint pipeline = Read(bytes, offset + 36);
            uint sets = Read(bytes, offset + 60);
            uint stages = Read(bytes, offset + 72);
            uint nameSize = Read(bytes, offset + 76);
            long cursor = (long)offset + ContainerAndReflectionSize;
            long end = (long)offset + length;
            if (sets > MaxUniformSets || stages == 0 || stages > StageIds.Length || shaders != stages || pipeline > 1 ||
                !Skip(ref cursor, sets * BindingSetSize + AlignedSize(nameSize), end) ||
                !SkipBindings(bytes, sets, ref cursor, end)) return false;

            long specializationOffset = cursor;
            if (!Skip(ref cursor, (long)specializations * SpecializationSize, end)) return false;
            uint reflected = ReadStages(bytes, stages, ref cursor, end);
            if (reflected == 0 || (pipeline == 1 ? reflected != (1u << 4) : (reflected & (1u << 4)) != 0)) return false;
            var codeSizes = new uint[StageIds.Length];
            if (!ReadShaderCode(bytes, stages, reflected, ref cursor, end, codeSizes) ||
                !CheckSpecializations(bytes, specializations, specializationOffset, codeSizes)) return false;

            return end - cursor >= FooterSize && Read(bytes, cursor) > 0 && Read(bytes, cursor) == end - cursor - FooterSize;
        }

        private static bool SkipBindings(byte[] bytes, uint sets, ref long cursor, long end)
        {
            for (uint i = 0; i < sets; i++)
            {
                if (end - cursor < sizeof(uint)) return false;
                long size = sizeof(uint) + (long)Read(bytes, cursor) * BindingSize;
                if (!Skip(ref cursor, size, end)) return false;
            }
            return true;
        }

        private static uint ReadStages(byte[] bytes, uint stages, ref long cursor, long end)
        {
            uint mask = 0;
            for (uint i = 0; i < stages; i++, cursor += sizeof(uint))
            {
                if (end - cursor < sizeof(uint)) return 0;
                uint stage = Read(bytes, cursor);
                if (Array.IndexOf(StageIds, stage) < 0 || (mask & (1u << (int)stage)) != 0) return 0;
                mask |= 1u << (int)stage;
            }
            return mask;
        }

        private static bool ReadShaderCode(byte[] bytes, uint stages, uint reflected, ref long cursor, long end, uint[] codeSizes)
        {
            for (uint i = 0; i < stages; i++)
            {
                if (end - cursor < ShaderHeaderSize) return false;
                uint stage = Read(bytes, cursor);
                uint compressed = Read(bytes, cursor + 4);
                uint flags = Read(bytes, cursor + 8);
                uint size = Read(bytes, cursor + 12);
                int index = Array.IndexOf(StageIds, stage);
                if (index < 0 || (reflected & (1u << (int)stage)) == 0 || codeSizes[index] != 0 ||
                    compressed == 0 || size > MaxShaderCodeBytes || flags > 1 ||
                    (flags == 0 ? compressed != size : compressed >= size)) return false;
                codeSizes[index] = size;
                if (!Skip(ref cursor, ShaderHeaderSize + AlignedSize(compressed), end)) return false;
            }
            return true;
        }

        private static bool CheckSpecializations(byte[] bytes, uint count, long cursor, uint[] codeSizes)
        {
            for (uint i = 0; i < count; i++, cursor += SpecializationSize)
            {
                if (Read(bytes, cursor) > 2) return false;
                for (int j = 0; j < codeSizes.Length; j++)
                {
                    ulong bit = BitConverter.ToUInt64(bytes, (int)cursor + 16 + j * 8);
                    ulong bits = (ulong)codeSizes[j] * 8;
                    if (bit != 0 && (bit > bits || bits - bit < SpecializationPatchBits)) return false;
                }
            }
            return true;
        }
    }
}
'@
}
