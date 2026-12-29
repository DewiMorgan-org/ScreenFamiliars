using System;

internal static class Program
{
    [STAThread]
    static void Main(string[] args) => IconArt.Write(args[0], icon => icon.Familiar());
}
