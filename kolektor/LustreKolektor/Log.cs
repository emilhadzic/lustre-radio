using System.Globalization;

namespace LustreKolektor;

/// <summary>Dnevnik kolektora: ekran i fajl log\kolektor-GGGGMMDD.log.</summary>
public static class Log
{
    private static readonly Lock Gate = new();
    private static string? _file;

    public static void To(string folder)
    {
        Directory.CreateDirectory(folder);
        _file = Path.Combine(folder, "kolektor-" + DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".log");
    }

    public static void Line(string text)
    {
        var line = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + " " + text;
        lock (Gate)
        {
            Console.WriteLine(line);
            if (_file is not null)
            {
                try
                {
                    File.AppendAllText(_file, line + Environment.NewLine);
                }
                catch (IOException)
                {
                    // dnevnik nije obavezan za rad
                }
            }
        }
    }
}
