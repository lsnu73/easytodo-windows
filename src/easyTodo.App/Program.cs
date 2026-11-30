using easyTodo.App.Update;

namespace easyTodo.App;

public static class Program
{
    [STAThread]
    public static void Main()
    {
        VelopackWiring.Create().Run();

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
}
