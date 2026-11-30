using Velopack;

namespace easyTodo.App.Update;

internal static class VelopackWiring
{
    public static VelopackApp Create() => VelopackApp.Build()
        .SetAutoApplyOnStartup(false);
}
