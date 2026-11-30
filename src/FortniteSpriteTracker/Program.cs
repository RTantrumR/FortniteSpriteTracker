using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace SpriteTracker
{
    /// <summary>
    /// FortniteSpriteTracker.exe                 overlay + tray (re-reads after every match)
    /// FortniteSpriteTracker.exe sync            one read, printed to the console
    /// FortniteSpriteTracker.exe unlink          remove the device auth from Epic and this PC
    /// FortniteSpriteTracker.exe show INV CAT    overlay from saved files, no account
    /// </summary>
    public static class Program
    {
        /// <summary>Set by a second launch: the running copy opens the collection.</summary>
        public const string OpenSignal = "FortniteSpriteTracker.open";

        [STAThread]
        public static int Main(string[] args)
        {
            var cmd = args.Length > 0 ? args[0].ToLowerInvariant() : "overlay";
            switch (cmd)
            {
                case "sync":
                    Native.AttachConsole(-1);
                    new Tracker((col, ch, err) =>
                    {
                        if (err != null) Console.WriteLine("Error: " + err);
                        if (col != null)
                            Console.WriteLine($"{col.ModuleName}: {col.Owned}/{col.Total}, mastered {col.Mastered}, dust {col.Dust}");
                        foreach (var c in ch) Console.WriteLine("   " + c.Item2);
                    }).Sync("cli");
                    return 0;
                case "unlink":
                    Native.AttachConsole(-1);
                    Tracker.Unlink();
                    Console.WriteLine("Device auth removed.");
                    return 0;
                case "show":
                    return RunUi(FilesReader(args[1], args[2]));
                default:
                    using (var mutex = new Mutex(false, "FortniteSpriteTracker.overlay", out bool createdNew))
                    using (var open = new EventWaitHandle(false, EventResetMode.AutoReset, OpenSignal))
                    {
                        if (!createdNew) { open.Set(); return 0; }  // already running: ask it to show the collection
                        return RunUi(null);
                    }
            }
        }

        static int RunUi(Func<string, (Dictionary<string, object>, object[])> reader)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (s, e) => LogCrash(e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => LogCrash(e.ExceptionObject as Exception);
            Application.Run(new App(reader));
            return 0;
        }

        static void LogCrash(Exception e)
        {
            try
            {
                Directory.CreateDirectory(Store.Home);
                File.AppendAllText(Path.Combine(Store.Home, "error.log"), $"{Store.Now()} {e}\n", Encoding.UTF8);
            }
            catch (Exception) { }
        }

        static Func<string, (Dictionary<string, object>, object[])> FilesReader(string invPath, string catPath) => module =>
        {
            var inv = J.Parse(File.ReadAllText(invPath, Encoding.UTF8));
            var cat = J.D(J.Parse(File.ReadAllText(catPath, Encoding.UTF8)));
            return (cat, J.Arr(J.Get(inv, "inventory")) ?? J.Arr(inv) ?? new object[0]);
        };
    }
}
