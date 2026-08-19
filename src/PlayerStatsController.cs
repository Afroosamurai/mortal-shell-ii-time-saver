using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TimeSaverTrainer
{
    internal sealed class PlayerStatsController : IDisposable
    {
        private const long GUObjectArrayRva = 0xB03AEE0;
        private const long HealthSetVtableRva = 0x990C528;
        private const long PlayerSetVtableRva = 0x9808700;
        private IntPtr handle;
        private long imageBase;
        private long playerHealthSet;
        private long playerAttributeSet;
        private float originalPrimaryCost, originalSecondaryCost, originalPpCost, originalResolveLost;
        private float originalGoldBase, originalGoldCurrent, originalGloomBase, originalGloomCurrent;
        private float originalCritBase, originalCritCurrent;
        private int processId;
        private DateTime nextResolve = DateTime.MinValue;

        public string Status { get; private set; }
        public bool HasPlayer { get { return playerHealthSet != 0; } }
        public bool HasPlayerAttributes { get { return playerAttributeSet != 0; } }

        public void Attach(Process process)
        {
            if (processId == process.Id && handle != IntPtr.Zero) return;
            Dispose();
            handle = Native.OpenProcess(0x438, false, process.Id);
            if (handle == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not open player stats");
            processId = process.Id;
            imageBase = process.MainModule.BaseAddress.ToInt64();
            ResolvePlayer();
        }

        public void Tick(bool infiniteHealth, bool infiniteShellHealth, bool infiniteResolve,
            bool infiniteHeals, bool infinitePpResource, bool noAbilityCosts,
            bool goldEnabled, float goldMultiplier, bool gloomEnabled, float gloomMultiplier,
            bool criticalEnabled, float criticalChance)
        {
            if (handle == IntPtr.Zero) return;
            if (DateTime.UtcNow >= nextResolve || !ValidatePlayer()) ResolvePlayer();
            if (playerHealthSet == 0) return;

            if (infiniteHealth)
            {
                WriteFloat(playerHealthSet + 0x68, ReadFloat(playerHealthSet + 0x78));
                WriteFloat(playerHealthSet + 0x6C, ReadFloat(playerHealthSet + 0x7C));
            }
            if (infiniteShellHealth)
            {
                WriteFloat(playerHealthSet + 0x88, ReadFloat(playerHealthSet + 0x98));
                WriteFloat(playerHealthSet + 0x8C, ReadFloat(playerHealthSet + 0x9C));
            }
            if (infiniteResolve)
            {
                WriteFloat(playerHealthSet + 0xD8, ReadFloat(playerHealthSet + 0xE8));
                WriteFloat(playerHealthSet + 0xDC, ReadFloat(playerHealthSet + 0xEC));
            }

            if (playerAttributeSet == 0) return;
            if (infiniteHeals)
                WriteFloat(playerAttributeSet + 0xEC, ReadFloat(playerAttributeSet + 0xFC));
            if (infinitePpResource)
                WriteFloat(playerAttributeSet + 0x19C, ReadFloat(playerAttributeSet + 0x1AC));
            if (noAbilityCosts)
            {
                WriteFloat(playerAttributeSet + 0xC8, 0); WriteFloat(playerAttributeSet + 0xCC, 0);
                WriteFloat(playerAttributeSet + 0xD8, 0); WriteFloat(playerAttributeSet + 0xDC, 0);
                WriteFloat(playerAttributeSet + 0x1B8, 0); WriteFloat(playerAttributeSet + 0x1BC, 0);
                WriteFloat(playerAttributeSet + 0xB8, 0); WriteFloat(playerAttributeSet + 0xBC, 0);
            }
            else
            {
                WriteFloat(playerAttributeSet + 0xC8, originalPrimaryCost); WriteFloat(playerAttributeSet + 0xCC, originalPrimaryCost);
                WriteFloat(playerAttributeSet + 0xD8, originalSecondaryCost); WriteFloat(playerAttributeSet + 0xDC, originalSecondaryCost);
                WriteFloat(playerAttributeSet + 0x1B8, originalPpCost); WriteFloat(playerAttributeSet + 0x1BC, originalPpCost);
                WriteFloat(playerAttributeSet + 0xB8, originalResolveLost); WriteFloat(playerAttributeSet + 0xBC, originalResolveLost);
            }
            ApplyOrRestore(0x138, 0x13C, goldEnabled, goldMultiplier, originalGoldBase, originalGoldCurrent);
            ApplyOrRestore(0x118, 0x11C, gloomEnabled, gloomMultiplier, originalGloomBase, originalGloomCurrent);
            ApplyOrRestore(0x58, 0x5C, criticalEnabled, criticalChance, originalCritBase, originalCritCurrent);
        }

        private void ApplyOrRestore(long baseOffset, long currentOffset, bool enabled, float value, float originalBase, float originalCurrent)
        {
            WriteFloat(playerAttributeSet + baseOffset, enabled ? value : originalBase);
            WriteFloat(playerAttributeSet + currentOffset, enabled ? value : originalCurrent);
        }

        private bool ValidatePlayer()
        {
            if (playerHealthSet == 0) return false;
            try
            {
                return ReadInt64(playerHealthSet) == imageBase + HealthSetVtableRva &&
                    (playerAttributeSet == 0 || ReadInt64(playerAttributeSet) == imageBase + PlayerSetVtableRva);
            }
            catch { return false; }
        }

        private void ResolvePlayer()
        {
            nextResolve = DateTime.UtcNow.AddSeconds(2);
            playerHealthSet = 0;
            playerAttributeSet = 0;
            byte[] array = Read(imageBase + GUObjectArrayRva, 0x30);
            long chunks = BitConverter.ToInt64(array, 0x10);
            int numElements = BitConverter.ToInt32(array, 0x24);
            int numChunks = BitConverter.ToInt32(array, 0x2C);
            long expectedVtable = imageBase + HealthSetVtableRva;
            long expectedPlayerVtable = imageBase + PlayerSetVtableRva;

            for (int chunkIndex = 0; chunkIndex < numChunks; chunkIndex++)
            {
                long chunk = ReadInt64(chunks + chunkIndex * 8L);
                if (chunk == 0) continue;
                int items = Math.Min(65536, numElements - chunkIndex * 65536);
                byte[] objectItems = Read(chunk, items * 24);
                for (int index = 0; index < items; index++)
                {
                    long obj = BitConverter.ToInt64(objectItems, index * 24);
                    if (obj == 0) continue;
                    try
                    {
                        long vtable = ReadInt64(obj);
                        if (vtable == expectedVtable)
                        {
                            float shellMax = ReadFloat(obj + 0x9C);
                            float resolveMax = ReadFloat(obj + 0xEC);
                            float healthMax = ReadFloat(obj + 0x7C);
                            if (shellMax > 0.0f && resolveMax > 0.0f && healthMax > 0.0f && healthMax < 10000.0f)
                                playerHealthSet = obj;
                        }
                        else if (vtable == expectedPlayerVtable)
                        {
                            float healMax = ReadFloat(obj + 0xFC);
                            float ppMax = ReadFloat(obj + 0x1AC);
                            float crit = ReadFloat(obj + 0x5C);
                            if (healMax > 0.0f && ppMax > 0.0f && crit >= 0.0f && crit <= 1.0f)
                            {
                                playerAttributeSet = obj;
                                CaptureOriginals();
                            }
                        }
                    }
                    catch { }
                }
            }
            if (playerHealthSet != 0 && playerAttributeSet != 0)
            {
                Status = "Player health and progression attributes resolved";
                return;
            }
            Status = "Player health set not found; load into gameplay";
        }

        private void CaptureOriginals()
        {
            originalPrimaryCost = ReadFloat(playerAttributeSet + 0xCC);
            originalSecondaryCost = ReadFloat(playerAttributeSet + 0xDC);
            originalPpCost = ReadFloat(playerAttributeSet + 0x1BC);
            originalResolveLost = ReadFloat(playerAttributeSet + 0xBC);
            originalGoldBase = ReadFloat(playerAttributeSet + 0x138); originalGoldCurrent = ReadFloat(playerAttributeSet + 0x13C);
            originalGloomBase = ReadFloat(playerAttributeSet + 0x118); originalGloomCurrent = ReadFloat(playerAttributeSet + 0x11C);
            originalCritBase = ReadFloat(playerAttributeSet + 0x58); originalCritCurrent = ReadFloat(playerAttributeSet + 0x5C);
        }

        private byte[] Read(long address, int count)
        {
            byte[] bytes = new byte[count];
            IntPtr read;
            if (!Native.ReadProcessMemory(handle, new IntPtr(address), bytes, count, out read) || read.ToInt64() != count)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "ReadProcessMemory failed");
            return bytes;
        }

        private long ReadInt64(long address) { return BitConverter.ToInt64(Read(address, 8), 0); }
        private float ReadFloat(long address) { return BitConverter.ToSingle(Read(address, 4), 0); }

        private void WriteFloat(long address, float value)
        {
            byte[] bytes = BitConverter.GetBytes(value);
            IntPtr written;
            if (!Native.WriteProcessMemory(handle, new IntPtr(address), bytes, 4, out written) || written.ToInt64() != 4)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "WriteProcessMemory failed");
        }

        public void Dispose()
        {
            if (handle != IntPtr.Zero)
            {
                if (playerAttributeSet != 0)
                {
                    try
                    {
                        WriteFloat(playerAttributeSet + 0xC8, originalPrimaryCost); WriteFloat(playerAttributeSet + 0xCC, originalPrimaryCost);
                        WriteFloat(playerAttributeSet + 0xD8, originalSecondaryCost); WriteFloat(playerAttributeSet + 0xDC, originalSecondaryCost);
                        WriteFloat(playerAttributeSet + 0x1B8, originalPpCost); WriteFloat(playerAttributeSet + 0x1BC, originalPpCost);
                        WriteFloat(playerAttributeSet + 0xB8, originalResolveLost); WriteFloat(playerAttributeSet + 0xBC, originalResolveLost);
                        WriteFloat(playerAttributeSet + 0x138, originalGoldBase); WriteFloat(playerAttributeSet + 0x13C, originalGoldCurrent);
                        WriteFloat(playerAttributeSet + 0x118, originalGloomBase); WriteFloat(playerAttributeSet + 0x11C, originalGloomCurrent);
                        WriteFloat(playerAttributeSet + 0x58, originalCritBase); WriteFloat(playerAttributeSet + 0x5C, originalCritCurrent);
                    }
                    catch { }
                }
                Native.CloseHandle(handle);
            }
            handle = IntPtr.Zero;
            imageBase = 0;
            playerHealthSet = 0;
            playerAttributeSet = 0;
            processId = 0;
        }

        private static class Native
        {
            [DllImport("kernel32.dll", SetLastError = true)]
            public static extern IntPtr OpenProcess(uint access, bool inherit, int processId);
            [DllImport("kernel32.dll", SetLastError = true)]
            public static extern bool ReadProcessMemory(IntPtr process, IntPtr address, byte[] buffer, int size, out IntPtr read);
            [DllImport("kernel32.dll", SetLastError = true)]
            public static extern bool WriteProcessMemory(IntPtr process, IntPtr address, byte[] buffer, int size, out IntPtr written);
            [DllImport("kernel32.dll")]
            public static extern bool CloseHandle(IntPtr handle);
        }
    }
}
