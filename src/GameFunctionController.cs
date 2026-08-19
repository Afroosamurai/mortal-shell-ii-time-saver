using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace TimeSaverTrainer
{
    internal sealed class GameFunctionController : IDisposable
    {
        private const long GUObjectArrayRva = 0xB03AEE0;
        private const long NamePoolRva = 0xAF57380;
        private IntPtr handle;
        private long imageBase;
        private int processId;
        private long playerController;
        private readonly Dictionary<string, long> functions = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

        public bool HasPlayerController { get { return playerController != 0; } }

        public void Attach(Process process)
        {
            if (processId == process.Id && handle != IntPtr.Zero) return;
            Dispose();
            handle = Native.OpenProcess(0x410, false, process.Id);
            if (handle == IntPtr.Zero) throw new InvalidOperationException("Could not open progression controller");
            processId = process.Id;
            imageBase = process.MainModule.BaseAddress.ToInt64();
            RefreshTargets();
        }

        public void RefreshTargets()
        {
            playerController = 0;
            functions.Clear();
            EnumerateObjects(delegate(long obj)
            {
                try
                {
                    long cls = ReadInt64(obj + 0x10);
                    string className = ReadObjectName(cls);
                    string name = ReadObjectName(obj);
                    if (String.Equals(className, "BP_PlayerController_C", StringComparison.OrdinalIgnoreCase) &&
                        name.StartsWith("BP_PlayerController_C_", StringComparison.OrdinalIgnoreCase))
                        playerController = obj;

                    if (String.Equals(className, "Function", StringComparison.OrdinalIgnoreCase))
                    {
                        long outer = ReadInt64(obj + 0x20);
                        if (String.Equals(ReadObjectName(outer), "BP_PlayerController_C", StringComparison.OrdinalIgnoreCase))
                            functions[name] = obj;
                    }
                }
                catch { }
            });
        }

        public bool TryQueueInt(MovementHook hook, string functionName, int value, int repeat, out string status)
        {
            return TryQueue(hook, functionName, BitConverter.GetBytes(value), 4, repeat, out status);
        }

        public bool TryQueueVoid(MovementHook hook, string functionName, int repeat, out string status)
        {
            return TryQueue(hook, functionName, new byte[0], 0, repeat, out status);
        }

        private bool TryQueue(MovementHook hook, string functionName, byte[] parameters, int expectedSize, int repeat, out string status)
        {
            try
            {
                if (playerController == 0) RefreshTargets();
                if (playerController == 0)
                {
                    status = "Player controller is not ready. Load into the world and retry.";
                    return false;
                }
                long function = FindPlayerFunction(functionName);
                if (function == 0)
                {
                    status = "This build did not expose " + functionName + ".";
                    return false;
                }
                int parameterSize = ReadUInt16(function + 0xB6);
                if (parameterSize != expectedSize)
                {
                    status = functionName + " signature changed; action refused.";
                    return false;
                }
                hook.QueueProcessEvent(new IntPtr(playerController), new IntPtr(function), parameters, repeat);
                status = functionName + (repeat > 1 ? " ×" + repeat : "") + " queued. Move briefly to apply it.";
                return true;
            }
            catch (Exception ex)
            {
                status = functionName + " refused: " + ex.Message;
                return false;
            }
        }

        private long FindPlayerFunction(string name)
        {
            long cached;
            if (functions.TryGetValue(name, out cached)) return cached;
            RefreshTargets();
            return functions.TryGetValue(name, out cached) ? cached : 0;
        }

        private delegate void ObjectVisitor(long obj);
        private void EnumerateObjects(ObjectVisitor visitor)
        {
            byte[] array = Read(imageBase + GUObjectArrayRva, 0x30);
            long chunks = BitConverter.ToInt64(array, 0x10);
            int num = BitConverter.ToInt32(array, 0x24), numChunks = BitConverter.ToInt32(array, 0x2C);
            for (int c = 0; c < numChunks; c++)
            {
                long chunk = ReadInt64(chunks + c * 8L); if (chunk == 0) continue;
                int count = Math.Min(65536, num - c * 65536); byte[] items = Read(chunk, count * 24);
                for (int i = 0; i < count; i++)
                {
                    long obj = BitConverter.ToInt64(items, i * 24); if (obj != 0) visitor(obj);
                }
            }
        }

        private string ReadObjectName(long obj)
        {
            if (obj == 0) return "";
            int id = ReadInt32(obj + 0x18), number = ReadInt32(obj + 0x1C);
            int block = (int)((uint)id >> 16), offset = id & 0xFFFF;
            long blockAddress = ReadInt64(imageBase + NamePoolRva + 0x10 + block * 8L);
            long entry = blockAddress + offset * 2L;
            ushort header = ReadUInt16(entry); bool wide = (header & 1) != 0; int length = header >> 6;
            if (length <= 0 || length > 1024) return "";
            byte[] data = Read(entry + 2, length * (wide ? 2 : 1));
            string name = wide ? Encoding.Unicode.GetString(data) : Encoding.ASCII.GetString(data);
            return number > 0 ? name + "_" + (number - 1) : name;
        }

        private byte[] Read(long address, int count)
        {
            byte[] bytes = new byte[count]; IntPtr read;
            if (!Native.ReadProcessMemory(handle, new IntPtr(address), bytes, count, out read) || read.ToInt64() != count)
                throw new InvalidOperationException("Could not read the supported game build");
            return bytes;
        }
        private long ReadInt64(long address) { return BitConverter.ToInt64(Read(address, 8), 0); }
        private int ReadInt32(long address) { return BitConverter.ToInt32(Read(address, 4), 0); }
        private ushort ReadUInt16(long address) { return BitConverter.ToUInt16(Read(address, 2), 0); }

        public void Dispose()
        {
            if (handle != IntPtr.Zero) Native.CloseHandle(handle);
            handle = IntPtr.Zero; imageBase = 0; processId = 0; playerController = 0; functions.Clear();
        }

        private static class Native
        {
            [DllImport("kernel32.dll", SetLastError = true)] public static extern IntPtr OpenProcess(uint access, bool inherit, int processId);
            [DllImport("kernel32.dll", SetLastError = true)] public static extern bool ReadProcessMemory(IntPtr process, IntPtr address, byte[] buffer, int size, out IntPtr read);
            [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr handle);
        }
    }
}
