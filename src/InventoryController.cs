using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace TimeSaverTrainer
{
    internal sealed class InventoryController : IDisposable
    {
        private const long GUObjectArrayRva = 0xB03AEE0;
        private const long NamePoolRva = 0xAF57380;
        private const long ManagerVtableRva = 0x9920AC0;
        private IntPtr handle;
        private long imageBase;
        private int processId;

        public void Attach(Process process)
        {
            if (processId == process.Id && handle != IntPtr.Zero) return;
            Dispose();
            handle = Native.OpenProcess(0x438, false, process.Id);
            if (handle == IntPtr.Zero) throw new InvalidOperationException("Could not open inventory");
            processId = process.Id;
            imageBase = process.MainModule.BaseAddress.ToInt64();
        }

        public bool TrySetExistingItemCount(string definitionName, int amount, out string status)
        {
            System.Collections.Generic.List<long> rows = FindItemRows(definitionName);
            if (rows.Count == 0)
            {
                status = definitionName + " is not in the inventory yet.";
                return false;
            }
            for (int i = 0; i < rows.Count; i++)
            {
                WriteInt32(rows[i] + 0x18, i == 0 ? amount : 0);
                WriteInt32(rows[i] + 0x1C, -1);
            }
            status = definitionName + " total set to " + amount + (rows.Count > 1 ? " (duplicate stacks normalized)." : ".");
            return true;
        }

        public bool TryGetCreationTargets(string definitionName, out IntPtr manager, out IntPtr itemClass)
        {
            manager = IntPtr.Zero; itemClass = IntPtr.Zero;
            long managerAddress = FindPopulatedManager();
            long classAddress = FindLoadedObject(definitionName);
            if (managerAddress == 0 || classAddress == 0) return false;
            manager = new IntPtr(managerAddress); itemClass = new IntPtr(classAddress);
            return true;
        }

        private long FindPopulatedManager()
        {
            byte[] array = Read(imageBase + GUObjectArrayRva, 0x30);
            long chunks = BitConverter.ToInt64(array, 0x10); int num = BitConverter.ToInt32(array, 0x24); int nc = BitConverter.ToInt32(array, 0x2C);
            long vtable = imageBase + ManagerVtableRva;
            long best = 0; int bestEntries = 0;
            for (int c = 0; c < nc; c++)
            {
                long chunk = ReadInt64(chunks + c * 8L); if (chunk == 0) continue;
                int count = Math.Min(65536, num - c * 65536); byte[] items = Read(chunk, count * 24);
                for (int i = 0; i < count; i++)
                {
                    long obj = BitConverter.ToInt64(items, i * 24); if (obj == 0) continue;
                    try
                    {
                        if (ReadInt64(obj) != vtable) continue;
                        int entries = ReadInt32(obj + 0x1E8);
                        if (entries > bestEntries && entries <= 2000) { best = obj; bestEntries = entries; }
                    }
                    catch { }
                }
            }
            return best;
        }

        private long FindLoadedObject(string name)
        {
            byte[] array = Read(imageBase + GUObjectArrayRva, 0x30);
            long chunks = BitConverter.ToInt64(array, 0x10); int num = BitConverter.ToInt32(array, 0x24); int nc = BitConverter.ToInt32(array, 0x2C);
            for (int c = 0; c < nc; c++)
            {
                long chunk = ReadInt64(chunks + c * 8L); if (chunk == 0) continue;
                int count = Math.Min(65536, num - c * 65536); byte[] items = Read(chunk, count * 24);
                for (int i = 0; i < count; i++)
                {
                    long obj = BitConverter.ToInt64(items, i * 24); if (obj == 0) continue;
                    try { if (String.Equals(ReadObjectName(obj), name, StringComparison.OrdinalIgnoreCase)) return obj; } catch { }
                }
            }
            return 0;
        }

        private System.Collections.Generic.List<long> FindItemRows(string definitionName)
        {
            var foundRows = new System.Collections.Generic.List<long>();
            byte[] array = Read(imageBase + GUObjectArrayRva, 0x30);
            long chunks = BitConverter.ToInt64(array, 0x10);
            int num = BitConverter.ToInt32(array, 0x24);
            int numChunks = BitConverter.ToInt32(array, 0x2C);
            long managerVtable = imageBase + ManagerVtableRva;

            for (int c = 0; c < numChunks; c++)
            {
                long chunk = ReadInt64(chunks + c * 8L);
                if (chunk == 0) continue;
                int count = Math.Min(65536, num - c * 65536);
                byte[] items = Read(chunk, count * 24);
                for (int i = 0; i < count; i++)
                {
                    long manager = BitConverter.ToInt64(items, i * 24);
                    if (manager == 0) continue;
                    try
                    {
                        if (ReadInt64(manager) != managerVtable) continue;
                        long data = ReadInt64(manager + 0x1E0);
                        int entries = ReadInt32(manager + 0x1E8);
                        if (data == 0 || entries <= 0 || entries > 2000) continue;
                        for (int e = 0; e < entries; e++)
                        {
                            long row = data + e * 0x20L;
                            long instance = ReadInt64(row + 0x10);
                            if (instance == 0) continue;
                            long itemDefinition = ReadInt64(instance + 0x1E0);
                            if (itemDefinition != 0 && String.Equals(ReadObjectName(itemDefinition), definitionName, StringComparison.OrdinalIgnoreCase))
                            {
                                foundRows.Add(row);
                            }
                        }
                    }
                    catch { }
                }
            }
            return foundRows;
        }

        private string ReadObjectName(long obj)
        {
            int id = ReadInt32(obj + 0x18);
            int number = ReadInt32(obj + 0x1C);
            int block = (int)((uint)id >> 16);
            int offset = id & 0xFFFF;
            long blockAddress = ReadInt64(imageBase + NamePoolRva + 0x10 + block * 8L);
            long entry = blockAddress + offset * 2L;
            ushort header = BitConverter.ToUInt16(Read(entry, 2), 0);
            bool wide = (header & 1) != 0;
            int length = header >> 6;
            if (length <= 0 || length > 1024) return "";
            byte[] data = Read(entry + 2, length * (wide ? 2 : 1));
            string name = wide ? Encoding.Unicode.GetString(data) : Encoding.ASCII.GetString(data);
            return number > 0 ? name + "_" + (number - 1) : name;
        }

        private byte[] Read(long address, int count)
        {
            byte[] bytes = new byte[count]; IntPtr read;
            if (!Native.ReadProcessMemory(handle, new IntPtr(address), bytes, count, out read) || read.ToInt64() != count) throw new InvalidOperationException();
            return bytes;
        }
        private long ReadInt64(long address) { return BitConverter.ToInt64(Read(address, 8), 0); }
        private int ReadInt32(long address) { return BitConverter.ToInt32(Read(address, 4), 0); }
        private void WriteInt32(long address, int value)
        {
            byte[] bytes = BitConverter.GetBytes(value); IntPtr written;
            if (!Native.WriteProcessMemory(handle, new IntPtr(address), bytes, 4, out written) || written.ToInt64() != 4) throw new InvalidOperationException("Inventory write failed");
        }
        public void Dispose() { if (handle != IntPtr.Zero) Native.CloseHandle(handle); handle = IntPtr.Zero; processId = 0; imageBase = 0; }
        private static class Native
        {
            [DllImport("kernel32.dll", SetLastError = true)] public static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
            [DllImport("kernel32.dll", SetLastError = true)] public static extern bool ReadProcessMemory(IntPtr process, IntPtr address, byte[] buffer, int size, out IntPtr read);
            [DllImport("kernel32.dll", SetLastError = true)] public static extern bool WriteProcessMemory(IntPtr process, IntPtr address, byte[] buffer, int size, out IntPtr written);
            [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr handle);
        }
    }
}
