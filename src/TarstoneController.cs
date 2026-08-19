using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace TimeSaverTrainer
{
    internal sealed class TarstoneController : IDisposable
    {
        private const long GUObjectArrayRva = 0xB03AEE0;
        private const long NamePoolRva = 0xAF57380;
        private const int LevelsMapOffset = 0x178;
        private const int EquippedWeaponMapOffset = 0x1D8;
        private const int EquippedSupportMapOffset = 0x228;
        private IntPtr handle;
        private long imageBase;
        private int processId;
        private long component;

        public bool HasComponent { get { return component != 0; } }

        public void Attach(Process process)
        {
            if (processId == process.Id && handle != IntPtr.Zero) return;
            Dispose();
            handle = Native.OpenProcess(0x438, false, process.Id);
            if (handle == IntPtr.Zero) throw new InvalidOperationException("Could not open Tarstone progression");
            processId = process.Id; imageBase = process.MainModule.BaseAddress.ToInt64();
            FindComponent();
        }

        public bool TrySetEquippedLevel(int displayedLevel, out string status)
        {
            try
            {
                if (displayedLevel < 1 || displayedLevel > 3) throw new ArgumentOutOfRangeException("displayedLevel");
                if (component == 0) FindComponent();
                if (component == 0) { status = "Tarstone component is not ready."; return false; }
                List<long> equippedDefinitions = GetEquippedDefinitions();
                if (equippedDefinitions.Count == 0) { status = "No equipped Tarstones were found."; return false; }

                long data = ReadInt64(component + LevelsMapOffset);
                long counts = ReadInt64(component + LevelsMapOffset + 8);
                int capacity = (int)(counts >> 32);
                if (data == 0 || capacity <= 0 || capacity > 512) { status = "Tarstone level map is unavailable."; return false; }

                int changed = 0; int internalLevel = displayedLevel - 1;
                for (int i = 0; i < capacity; i++)
                {
                    long row = data + i * 0x20L;
                    long definition = ReadInt64(row);
                    if (!equippedDefinitions.Contains(definition)) continue;
                    WriteInt32(row + 8, internalLevel);
                    changed++;
                }
                status = changed == 0
                    ? "Equipped Tarstones were not present in the saved level map."
                    : changed + " equipped Tarstone" + (changed == 1 ? "" : "s") + " set to Level " + displayedLevel + ". Re-equip once if the menu is already open.";
                return changed > 0;
            }
            catch (Exception ex) { status = "Tarstone edit refused: " + ex.Message; return false; }
        }

        public string GetSummary()
        {
            try
            {
                if (component == 0) return "Tarstones load after entering the world.";
                List<long> equipped = GetEquippedDefinitions();
                if (equipped.Count == 0) return "No equipped Tarstones detected.";
                int[] levels = new int[3];
                long data = ReadInt64(component + LevelsMapOffset), counts = ReadInt64(component + LevelsMapOffset + 8);
                int capacity = (int)(counts >> 32);
                for (int i = 0; i < capacity && i < 512; i++)
                {
                    long row = data + i * 0x20L, definition = ReadInt64(row);
                    if (!equipped.Contains(definition)) continue;
                    int level = ReadInt32(row + 8); if (level >= 0 && level < 3) levels[level]++;
                }
                return equipped.Count + " equipped — L1: " + levels[0] + "  L2: " + levels[1] + "  L3: " + levels[2];
            }
            catch { return "Tarstone status unavailable."; }
        }

        private List<long> GetEquippedDefinitions()
        {
            var result = new List<long>();
            ReadEquippedMap(EquippedWeaponMapOffset, result);
            ReadEquippedMap(EquippedSupportMapOffset, result);
            return result;
        }

        private void ReadEquippedMap(int offset, List<long> output)
        {
            long data = ReadInt64(component + offset), counts = ReadInt64(component + offset + 8);
            int capacity = (int)(counts >> 32);
            if (data == 0 || capacity <= 0 || capacity > 256) return;
            for (int i = 0; i < capacity; i++)
            {
                long row = data + i * 0x18L, definition = ReadInt64(row), instance = ReadInt64(row + 8);
                if (definition == 0 || instance == 0) continue;
                try
                {
                    string name = ReadObjectName(definition);
                    if ((name.StartsWith("ID_Melee_", StringComparison.OrdinalIgnoreCase) ||
                         name.StartsWith("ID_Sidearm_", StringComparison.OrdinalIgnoreCase) ||
                         name.StartsWith("ID_Support_", StringComparison.OrdinalIgnoreCase)) && !output.Contains(definition))
                        output.Add(definition);
                }
                catch { }
            }
        }

        private void FindComponent()
        {
            component = 0;
            byte[] array = Read(imageBase + GUObjectArrayRva, 0x30);
            long chunks = BitConverter.ToInt64(array, 0x10); int num = BitConverter.ToInt32(array, 0x24), nc = BitConverter.ToInt32(array, 0x2C);
            for (int c = 0; c < nc && component == 0; c++)
            {
                long chunk = ReadInt64(chunks + c * 8L); if (chunk == 0) continue;
                int count = Math.Min(65536, num - c * 65536); byte[] items = Read(chunk, count * 24);
                for (int i = 0; i < count; i++)
                {
                    long obj = BitConverter.ToInt64(items, i * 24); if (obj == 0) continue;
                    try
                    {
                        if (String.Equals(ReadObjectName(obj), "TarstoneComponent", StringComparison.OrdinalIgnoreCase) &&
                            String.Equals(ReadObjectName(ReadInt64(obj + 0x10)), "BPC_TarstoneComponent_C", StringComparison.OrdinalIgnoreCase))
                        { component = obj; break; }
                    }
                    catch { }
                }
            }
        }

        private string ReadObjectName(long obj)
        {
            if (obj == 0) return "";
            int id = ReadInt32(obj + 0x18), number = ReadInt32(obj + 0x1C), block = (int)((uint)id >> 16), offset = id & 0xFFFF;
            long entry = ReadInt64(imageBase + NamePoolRva + 0x10 + block * 8L) + offset * 2L;
            ushort header = BitConverter.ToUInt16(Read(entry, 2), 0); bool wide = (header & 1) != 0; int length = header >> 6;
            if (length <= 0 || length > 1024) return "";
            byte[] bytes = Read(entry + 2, length * (wide ? 2 : 1)); string name = wide ? Encoding.Unicode.GetString(bytes) : Encoding.ASCII.GetString(bytes);
            return number > 0 ? name + "_" + (number - 1) : name;
        }
        private byte[] Read(long address, int count) { byte[] b = new byte[count]; IntPtr r; if (!Native.ReadProcessMemory(handle, new IntPtr(address), b, count, out r) || r.ToInt64() != count) throw new InvalidOperationException(); return b; }
        private long ReadInt64(long address) { return BitConverter.ToInt64(Read(address, 8), 0); }
        private int ReadInt32(long address) { return BitConverter.ToInt32(Read(address, 4), 0); }
        private void WriteInt32(long address, int value) { byte[] b = BitConverter.GetBytes(value); IntPtr w; if (!Native.WriteProcessMemory(handle, new IntPtr(address), b, 4, out w) || w.ToInt64() != 4) throw new InvalidOperationException("Tarstone write failed"); }

        public void Dispose() { if (handle != IntPtr.Zero) Native.CloseHandle(handle); handle = IntPtr.Zero; imageBase = 0; processId = 0; component = 0; }
        private static class Native
        {
            [DllImport("kernel32.dll", SetLastError = true)] public static extern IntPtr OpenProcess(uint access, bool inherit, int processId);
            [DllImport("kernel32.dll", SetLastError = true)] public static extern bool ReadProcessMemory(IntPtr process, IntPtr address, byte[] buffer, int size, out IntPtr read);
            [DllImport("kernel32.dll", SetLastError = true)] public static extern bool WriteProcessMemory(IntPtr process, IntPtr address, byte[] buffer, int size, out IntPtr written);
            [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr handle);
        }
    }
}
