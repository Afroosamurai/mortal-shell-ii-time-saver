using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace TimeSaverTrainer
{
    internal sealed class MovementHook : IDisposable
    {
        private const long PatchRva = 0x5B1042A;
        private const long AddItemByClassRva = 0x5B9EEA0;
        private const long ProcessEventRva = 0x1619320;
        private static readonly byte[] Original = { 0xF3, 0x0F, 0x59, 0x58, 0x08 };

        private IntPtr processHandle;
        private IntPtr patchAddress;
        private IntPtr caveAddress;
        private int processId;
        private bool installed;
        private IntPtr addItemFunction;
        private IntPtr processEventFunction;
        private int multiplierOffset, commandFlagOffset, managerOffset, itemClassOffset, amountOffset;
        private int eventTargetOffset, eventFunctionOffset, eventRepeatOffset, eventParamsOffset;

        public bool IsAttached { get { return processHandle != IntPtr.Zero; } }
        public bool IsInstalled { get { return installed; } }

        public void Attach(Process process)
        {
            if (processId == process.Id && processHandle != IntPtr.Zero) return;
            Dispose();

            processHandle = Native.OpenProcess(
                Native.ProcessVmOperation | Native.ProcessVmRead | Native.ProcessVmWrite | Native.ProcessQueryInformation,
                false, process.Id);
            if (processHandle == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not open the game process");

            processId = process.Id;
            patchAddress = Add(process.MainModule.BaseAddress, PatchRva);
            addItemFunction = Add(process.MainModule.BaseAddress, AddItemByClassRva);
            processEventFunction = Add(process.MainModule.BaseAddress, ProcessEventRva);

            // Recover only our own recognizable hook after an unclean trainer exit.
            // The target cave must begin with the displaced instruction and pushfq.
            byte[] current = Read(patchAddress, Original.Length);
            if (current[0] == 0xE9)
            {
                int displacement = BitConverter.ToInt32(current, 1);
                IntPtr oldCave = Add(patchAddress, 5L + displacement);
                byte[] marker = Read(oldCave, Original.Length + 1);
                if (!marker.Take(Original.Length).SequenceEqual(Original) || marker[Original.Length] != 0x9C)
                    throw new InvalidOperationException("An unknown movement patch is active; refusing to overwrite it");
                WriteCode(patchAddress, Original);
            }
        }

        public void SetMultiplier(float multiplier)
        {
            if (multiplier < 0.5f || multiplier > 5.0f)
                throw new ArgumentOutOfRangeException("multiplier");
            if (!IsAttached) throw new InvalidOperationException("Game is not attached");
            if (!installed) Install();
            Write(Add(caveAddress, multiplierOffset), BitConverter.GetBytes(multiplier));
        }

        public void QueueAddItem(IntPtr manager, IntPtr itemClass, int amount)
        {
            if (!IsAttached) throw new InvalidOperationException("Game is not attached");
            if (manager == IntPtr.Zero || itemClass == IntPtr.Zero || amount < 1)
                throw new ArgumentException("Invalid inventory add request");
            if (!installed) Install();
            EnsureCommandSlotFree();
            Write(Add(caveAddress, managerOffset), BitConverter.GetBytes(manager.ToInt64()));
            Write(Add(caveAddress, itemClassOffset), BitConverter.GetBytes(itemClass.ToInt64()));
            Write(Add(caveAddress, amountOffset), BitConverter.GetBytes(amount));
            Write(Add(caveAddress, commandFlagOffset), new byte[] { 1 });
        }

        public void QueueProcessEvent(IntPtr target, IntPtr function, byte[] parameters, int repeat)
        {
            if (!IsAttached) throw new InvalidOperationException("Game is not attached");
            if (target == IntPtr.Zero || function == IntPtr.Zero)
                throw new ArgumentException("Invalid game function request");
            if (parameters == null) parameters = new byte[0];
            if (parameters.Length > 256) throw new ArgumentException("Game function parameters are too large");
            if (repeat < 1 || repeat > 8) throw new ArgumentOutOfRangeException("repeat");
            if (!installed) Install();
            EnsureCommandSlotFree();

            byte[] buffer = new byte[256];
            Array.Copy(parameters, buffer, parameters.Length);
            Write(Add(caveAddress, eventTargetOffset), BitConverter.GetBytes(target.ToInt64()));
            Write(Add(caveAddress, eventFunctionOffset), BitConverter.GetBytes(function.ToInt64()));
            Write(Add(caveAddress, eventRepeatOffset), BitConverter.GetBytes(repeat));
            Write(Add(caveAddress, eventParamsOffset), buffer);
            Write(Add(caveAddress, commandFlagOffset), new byte[] { 2 });
        }

        private void EnsureCommandSlotFree()
        {
            if (Read(Add(caveAddress, commandFlagOffset), 1)[0] != 0)
                throw new InvalidOperationException("A previous action is still queued. Move briefly, then retry.");
        }

        private void Install()
        {
            byte[] current = Read(patchAddress, Original.Length);
            if (!current.SequenceEqual(Original))
                throw new InvalidOperationException("Movement signature mismatch; refusing to patch");

            caveAddress = AllocateNear(patchAddress);
            if (caveAddress == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not allocate a nearby movement code cave");

            var cave = new List<byte>();
            cave.AddRange(Original); // Preserve the game's final movement multiplier.

            cave.Add(0x9C); // pushfq; calls must not alter flags around the displaced mulss
            int compareStart = cave.Count;
            cave.AddRange(new byte[] { 0x80, 0x3D, 0, 0, 0, 0, 0 }); // cmp byte ptr [command], 0
            int noCommandJump = cave.Count;
            cave.AddRange(new byte[] { 0x0F, 0x84, 0, 0, 0, 0 });

            cave.AddRange(new byte[] { 0x48, 0x81, 0xEC, 0xC8, 0, 0, 0 }); // aligned shadow/save area
            cave.AddRange(new byte[] { 0x48, 0x89, 0x44, 0x24, 0x20 }); // save volatile GPRs
            cave.AddRange(new byte[] { 0x48, 0x89, 0x4C, 0x24, 0x28 });
            cave.AddRange(new byte[] { 0x48, 0x89, 0x54, 0x24, 0x30 });
            cave.AddRange(new byte[] { 0x4C, 0x89, 0x44, 0x24, 0x38 });
            cave.AddRange(new byte[] { 0x4C, 0x89, 0x4C, 0x24, 0x40 });
            cave.AddRange(new byte[] { 0x4C, 0x89, 0x54, 0x24, 0x48 });
            cave.AddRange(new byte[] { 0x4C, 0x89, 0x5C, 0x24, 0x50 });
            for (byte xmm = 0; xmm < 6; xmm++)
                cave.AddRange(new byte[] { 0x0F, 0x11, (byte)(0x44 + xmm * 8), 0x24, (byte)(0x60 + xmm * 0x10) });

            int compareAdd = cave.Count;
            cave.AddRange(new byte[] { 0x80, 0x3D, 0, 0, 0, 0, 1 });
            int processJump = cave.Count;
            cave.AddRange(new byte[] { 0x0F, 0x85, 0, 0, 0, 0 });

            int managerLoad = cave.Count;
            cave.AddRange(new byte[] { 0x48, 0x8B, 0x0D, 0, 0, 0, 0 });
            int classLoad = cave.Count;
            cave.AddRange(new byte[] { 0x48, 0x8B, 0x15, 0, 0, 0, 0 });
            int amountLoad = cave.Count;
            cave.AddRange(new byte[] { 0x44, 0x8B, 0x05, 0, 0, 0, 0 });
            cave.AddRange(new byte[] { 0x48, 0xB8 }); cave.AddRange(BitConverter.GetBytes(addItemFunction.ToInt64()));
            cave.AddRange(new byte[] { 0xFF, 0xD0 });
            int addToClearJump = cave.Count;
            cave.AddRange(new byte[] { 0xE9, 0, 0, 0, 0 });

            int processStart = cave.Count;
            int compareProcess = cave.Count;
            cave.AddRange(new byte[] { 0x80, 0x3D, 0, 0, 0, 0, 2 });
            int invalidToClearJump = cave.Count;
            cave.AddRange(new byte[] { 0x0F, 0x85, 0, 0, 0, 0 });
            int targetLoad = cave.Count;
            cave.AddRange(new byte[] { 0x48, 0x8B, 0x0D, 0, 0, 0, 0 });
            int eventFunctionLoad = cave.Count;
            cave.AddRange(new byte[] { 0x48, 0x8B, 0x15, 0, 0, 0, 0 });
            int paramsLoad = cave.Count;
            cave.AddRange(new byte[] { 0x4C, 0x8D, 0x05, 0, 0, 0, 0 });
            cave.AddRange(new byte[] { 0x48, 0xB8 }); cave.AddRange(BitConverter.GetBytes(processEventFunction.ToInt64()));
            cave.AddRange(new byte[] { 0xFF, 0xD0 });
            int decrementRepeat = cave.Count;
            cave.AddRange(new byte[] { 0x83, 0x2D, 0, 0, 0, 0, 1 });
            int repeatToRestoreJump = cave.Count;
            cave.AddRange(new byte[] { 0x0F, 0x85, 0, 0, 0, 0 });

            int clearStart = cave.Count;
            cave.AddRange(new byte[] { 0xC6, 0x05, 0, 0, 0, 0, 0 });
            int restoreStart = cave.Count;
            for (int xmm = 5; xmm >= 0; xmm--)
                cave.AddRange(new byte[] { 0x0F, 0x10, (byte)(0x44 + xmm * 8), 0x24, (byte)(0x60 + xmm * 0x10) });
            cave.AddRange(new byte[] { 0x4C, 0x8B, 0x5C, 0x24, 0x50 });
            cave.AddRange(new byte[] { 0x4C, 0x8B, 0x54, 0x24, 0x48 });
            cave.AddRange(new byte[] { 0x4C, 0x8B, 0x4C, 0x24, 0x40 });
            cave.AddRange(new byte[] { 0x4C, 0x8B, 0x44, 0x24, 0x38 });
            cave.AddRange(new byte[] { 0x48, 0x8B, 0x54, 0x24, 0x30 });
            cave.AddRange(new byte[] { 0x48, 0x8B, 0x4C, 0x24, 0x28 });
            cave.AddRange(new byte[] { 0x48, 0x8B, 0x44, 0x24, 0x20 });
            cave.AddRange(new byte[] { 0x48, 0x81, 0xC4, 0xC8, 0, 0, 0 });
            int noCommand = cave.Count;
            cave.Add(0x9D); // popfq
            int afterCommand = cave.Count;

            int movementMultiply = cave.Count;
            cave.AddRange(new byte[] { 0xF3, 0x0F, 0x59, 0x1D, 0, 0, 0, 0 });
            int returnJump = cave.Count;
            cave.AddRange(new byte[] { 0xE9, 0, 0, 0, 0 });

            multiplierOffset = cave.Count; cave.AddRange(BitConverter.GetBytes(1.0f));
            commandFlagOffset = cave.Count; cave.AddRange(new byte[] { 0, 0, 0, 0 });
            managerOffset = cave.Count; cave.AddRange(new byte[8]);
            itemClassOffset = cave.Count; cave.AddRange(new byte[8]);
            amountOffset = cave.Count; cave.AddRange(new byte[4]);
            eventTargetOffset = cave.Count; cave.AddRange(new byte[8]);
            eventFunctionOffset = cave.Count; cave.AddRange(new byte[8]);
            eventRepeatOffset = cave.Count; cave.AddRange(new byte[4]);
            eventParamsOffset = cave.Count; cave.AddRange(new byte[256]);

            PatchInt32(cave, compareStart + 2, commandFlagOffset - (compareStart + 7));
            PatchInt32(cave, noCommandJump + 2, noCommand - (noCommandJump + 6));
            PatchInt32(cave, compareAdd + 2, commandFlagOffset - (compareAdd + 7));
            PatchInt32(cave, processJump + 2, processStart - (processJump + 6));
            PatchInt32(cave, managerLoad + 3, managerOffset - (managerLoad + 7));
            PatchInt32(cave, classLoad + 3, itemClassOffset - (classLoad + 7));
            PatchInt32(cave, amountLoad + 3, amountOffset - (amountLoad + 7));
            PatchInt32(cave, addToClearJump + 1, clearStart - (addToClearJump + 5));
            PatchInt32(cave, compareProcess + 2, commandFlagOffset - (compareProcess + 7));
            PatchInt32(cave, invalidToClearJump + 2, clearStart - (invalidToClearJump + 6));
            PatchInt32(cave, targetLoad + 3, eventTargetOffset - (targetLoad + 7));
            PatchInt32(cave, eventFunctionLoad + 3, eventFunctionOffset - (eventFunctionLoad + 7));
            PatchInt32(cave, paramsLoad + 3, eventParamsOffset - (paramsLoad + 7));
            PatchInt32(cave, decrementRepeat + 2, eventRepeatOffset - (decrementRepeat + 7));
            PatchInt32(cave, repeatToRestoreJump + 2, restoreStart - (repeatToRestoreJump + 6));
            PatchInt32(cave, clearStart + 2, commandFlagOffset - (clearStart + 7));
            PatchInt32(cave, movementMultiply + 4, multiplierOffset - (movementMultiply + 8));
            int returnDisplacement = Relative32(Add(caveAddress, returnJump + 5), Add(patchAddress, 5));
            PatchInt32(cave, returnJump + 1, returnDisplacement);
            Write(caveAddress, cave.ToArray());

            byte[] jump = new byte[5];
            jump[0] = 0xE9;
            int caveDisplacement = Relative32(Add(patchAddress, 5), caveAddress);
            Array.Copy(BitConverter.GetBytes(caveDisplacement), 0, jump, 1, 4);
            WriteCode(patchAddress, jump);
            installed = true;
        }

        private static void PatchInt32(List<byte> bytes, int offset, int value)
        {
            byte[] encoded = BitConverter.GetBytes(value);
            for (int i = 0; i < 4; i++) bytes[offset + i] = encoded[i];
        }

        private IntPtr AllocateNear(IntPtr target)
        {
            const long step = 0x10000;
            const long maxDistance = 0x70000000;
            long origin = target.ToInt64() & ~0xFFFFL;

            for (long distance = step; distance < maxDistance; distance += step)
            {
                long high = origin + distance;
                IntPtr result = Native.VirtualAllocEx(processHandle, new IntPtr(high), new UIntPtr(0x1000),
                    Native.MemCommit | Native.MemReserve, Native.PageExecuteReadWrite);
                if (result != IntPtr.Zero) return result;

                long low = origin - distance;
                if (low > 0)
                {
                    result = Native.VirtualAllocEx(processHandle, new IntPtr(low), new UIntPtr(0x1000),
                        Native.MemCommit | Native.MemReserve, Native.PageExecuteReadWrite);
                    if (result != IntPtr.Zero) return result;
                }
            }
            return IntPtr.Zero;
        }

        private byte[] Read(IntPtr address, int count)
        {
            byte[] bytes = new byte[count];
            IntPtr read;
            if (!Native.ReadProcessMemory(processHandle, address, bytes, count, out read) || read.ToInt64() != count)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "ReadProcessMemory failed");
            return bytes;
        }

        private void Write(IntPtr address, byte[] bytes)
        {
            IntPtr written;
            if (!Native.WriteProcessMemory(processHandle, address, bytes, bytes.Length, out written) || written.ToInt64() != bytes.Length)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "WriteProcessMemory failed");
        }

        private void WriteCode(IntPtr address, byte[] bytes)
        {
            uint oldProtection;
            if (!Native.VirtualProtectEx(processHandle, address, new UIntPtr((uint)bytes.Length), Native.PageExecuteReadWrite, out oldProtection))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "VirtualProtectEx failed");
            try
            {
                Write(address, bytes);
                Native.FlushInstructionCache(processHandle, address, new UIntPtr((uint)bytes.Length));
            }
            finally
            {
                uint ignored;
                Native.VirtualProtectEx(processHandle, address, new UIntPtr((uint)bytes.Length), oldProtection, out ignored);
            }
        }

        private static IntPtr Add(IntPtr address, long offset) { return new IntPtr(address.ToInt64() + offset); }

        private static int Relative32(IntPtr fromInstructionEnd, IntPtr destination)
        {
            long delta = destination.ToInt64() - fromInstructionEnd.ToInt64();
            if (delta < Int32.MinValue || delta > Int32.MaxValue)
                throw new InvalidOperationException("Allocated code cave is outside relative-jump range");
            return (int)delta;
        }

        public void Dispose()
        {
            if (processHandle != IntPtr.Zero)
            {
                if (installed)
                {
                    try { WriteCode(patchAddress, Original); }
                    catch { }
                }
                Native.CloseHandle(processHandle);
            }
            processHandle = IntPtr.Zero;
            patchAddress = IntPtr.Zero;
            caveAddress = IntPtr.Zero;
            addItemFunction = IntPtr.Zero;
            processEventFunction = IntPtr.Zero;
            processId = 0;
            installed = false;
        }

        private static class Native
        {
            public const uint ProcessVmOperation = 0x0008;
            public const uint ProcessVmRead = 0x0010;
            public const uint ProcessVmWrite = 0x0020;
            public const uint ProcessQueryInformation = 0x0400;
            public const uint MemCommit = 0x1000;
            public const uint MemReserve = 0x2000;
            public const uint PageExecuteReadWrite = 0x40;

            [DllImport("kernel32.dll", SetLastError = true)]
            public static extern IntPtr OpenProcess(uint access, bool inherit, int processId);
            [DllImport("kernel32.dll", SetLastError = true)]
            public static extern bool ReadProcessMemory(IntPtr process, IntPtr address, byte[] buffer, int size, out IntPtr read);
            [DllImport("kernel32.dll", SetLastError = true)]
            public static extern bool WriteProcessMemory(IntPtr process, IntPtr address, byte[] buffer, int size, out IntPtr written);
            [DllImport("kernel32.dll", SetLastError = true)]
            public static extern IntPtr VirtualAllocEx(IntPtr process, IntPtr address, UIntPtr size, uint allocationType, uint protection);
            [DllImport("kernel32.dll", SetLastError = true)]
            public static extern bool VirtualProtectEx(IntPtr process, IntPtr address, UIntPtr size, uint newProtection, out uint oldProtection);
            [DllImport("kernel32.dll", SetLastError = true)]
            public static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);
            [DllImport("kernel32.dll")]
            public static extern bool CloseHandle(IntPtr handle);
        }
    }
}
