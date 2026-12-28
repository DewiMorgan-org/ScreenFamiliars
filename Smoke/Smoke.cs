using ScreenFamiliars;
using System.Windows;

static class Smoke
{
    sealed class Sample : Player
    {
        public override int W => 32;
        public override int H => 32;
        public override byte[] Frame { get; } = new byte[4096];
        public override Dictionary<string, double> Animations { get; } = new() { { "test", 1 } };
        public override string Details => "Test";
        public override void Paint(string clip, double time) => Frame[99] = 255;
    }
    [STAThread]
    static int Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += async (_, _) =>
        {
            try
            {
                var desk = new Desktop(false);
                var missing = new Settings();
                foreach (var game in Game.All) missing.Folders[game.Id] = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
                desk.Catalog = new Library(missing, false);
                var window = new LibraryWindow(desk) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
                window.Populate(); window.Show();
                var bar = Tools.Bar(desk); bar.Opacity = 0; bar.Show();
                var pet = new Pet(desk, new Entry(Game.All[0], 1, "Test", "", "Test"), new Sample(), "sample", null) { Opacity = 0 };
                desk.Pets.Add(pet); pet.Show();
                await Task.Delay(160);
                desk.ToggleHide(); if (pet.IsVisible) throw new Exception("hide");
                desk.ToggleHide(); if (!pet.IsVisible || desk.Layout().Count != 1) throw new Exception("restore");
                pet.ResizePet(); pet.Close();
                if (desk.Pets.Count != 0) throw new Exception("dispose");
                desk.Closing = true;
                Console.WriteLine("Passed library, control bar, test pet, hide/show and close checks.");
                app.Shutdown(0);
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); app.Shutdown(1); }
        };
        return app.Run();
    }
}
