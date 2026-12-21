using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace Anteckna
{
    /// <summary>
    /// Dikteras talmotor (diktera-server.exe, Pianissimo-sv på processorn), startad av Anteckna på en egen port så att
    /// Diktera och Anteckna inte delar inspelning. Motorn läses ur Dikteras installation och startas först när du
    /// startar en anteckning; den stängs när Anteckna avslutas.
    /// </summary>
    internal sealed class Motorn : IDisposable
    {
        readonly Installningar inst;
        Process? process;
        public bool Redo { get; private set; }
        int port;

        /// <summary>En ledig port som ingen annan lyssnar på. En fast port kan krocka med Dikteras egen motor (som
        /// Diktera själv kör), och då skulle Anteckna skicka sitt ljud till Dikteras motor.</summary>
        static int LedigPort()
        {
            using var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            l.Start();
            int p = ((System.Net.IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return p;
        }

        public Motorn(Installningar inst) { this.inst = inst; }

        public string? Fel { get; private set; }

        public void Starta()
        {
            if (process is { HasExited: false }) return;
            // Provläget kan köra en annan talmotor än den installerade (till exempel Dikteras nästa version), med ANTECKNA_MOTOR och ANTECKNA_MOTOR_ARGS. Utan variablerna används Dikteras installation.
            string exe = Environment.GetEnvironmentVariable("ANTECKNA_MOTOR") is { Length: > 0 } m ? m : inst.Motor;
            string fore = Environment.GetEnvironmentVariable("ANTECKNA_MOTOR_ARGS") is { Length: > 0 } a ? a + " " : "";
            if (!File.Exists(exe)) { Fel = "Hittar inte Dikteras talmotor. Installera Diktera först."; Logg.Skriv(Fel + " " + exe); return; }
            try
            {
                port = inst.Port > 0 ? inst.Port : LedigPort();
                process?.Dispose();
                process = Process.Start(new ProcessStartInfo(exe, $"{fore}--port {port} --threads {inst.Tradar}")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = Path.GetDirectoryName(exe) ?? "",
                });
                if (process != null) Jobb.Knyt(process);
                Logg.Skriv($"Talmotorn startad, pid {process?.Id}, port {port}");
            }
            catch (Exception e) when (e is Win32Exception or IOException or InvalidOperationException or System.Net.Sockets.SocketException) { Fel = "Talmotorn gick inte att starta."; Logg.Skriv(Fel + " " + e.Message); }
        }

        /// <summary>En anslutning för kanalen till motorn som startats.</summary>
        public Motorklient NyKlient(string kanal) => new(port, kanal, () => Redo = true);

        public void Dispose()
        {
            try { if (process is { HasExited: false }) process.Kill(true); }
            catch (InvalidOperationException e) { Logg.Skriv("Talmotorn gick inte att stänga: " + e.Message); }
            catch (Win32Exception e) { Logg.Skriv("Talmotorn gick inte att stänga: " + e.Message); }
            process?.Dispose();
            process = null;
        }
    }

    /// <summary>Talmotorn hör till Anteckna: stängs Anteckna på något sätt, också om den kraschar, stängs motorn
    /// (ett Windows-jobb med KILL_ON_JOB_CLOSE). Går jobbet inte att skapa loggas felet från Windows.</summary>
    internal static class Jobb
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern IntPtr CreateJobObject(IntPtr a, string? namn);

        [DllImport("kernel32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool SetInformationJobObject(IntPtr job, int klass, ref Info info, int storlek);

        [DllImport("kernel32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

        const int JobObjectExtendedLimitInformation = 9;
        const uint JobObjectLimitKillOnJobClose = 0x2000;

        [StructLayout(LayoutKind.Sequential)]
        struct Info
        {
            public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass, SchedulingClass;
            public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount, ReadTransferCount, WriteTransferCount, OtherTransferCount;
            public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
        }

        static IntPtr jobb;

        public static void Knyt(Process p)
        {
            if (jobb == IntPtr.Zero)
            {
                jobb = CreateJobObject(IntPtr.Zero, null);
                if (jobb == IntPtr.Zero) { Logg.Skriv("Jobbet gick inte att skapa: " + Windowsfel.Text()); return; }
                var info = new Info { LimitFlags = JobObjectLimitKillOnJobClose };
                if (!SetInformationJobObject(jobb, JobObjectExtendedLimitInformation, ref info, Marshal.SizeOf<Info>()))
                    Logg.Skriv("Jobbet stänger inte talmotorn med Anteckna: " + Windowsfel.Text());
            }
            if (!AssignProcessToJobObject(jobb, p.Handle))
                Logg.Skriv("Talmotorn gick inte att knyta till jobbet: " + Windowsfel.Text());
        }
    }
}
