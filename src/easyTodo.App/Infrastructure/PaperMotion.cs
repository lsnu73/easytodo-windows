namespace easyTodo.App.Infrastructure;

public enum AnimationSpeed
{
    Off,
    Fast,
    Full,
}

public static class PaperMotion
{
    public static readonly TimeSpan StandardDuration = TimeSpan.FromMilliseconds(300);

    public static AnimationSpeed Speed { get; set; } = AnimationSpeed.Full;

    public static TimeSpan CurrentDuration => Scale(StandardDuration);

    public static TimeSpan Scale(TimeSpan duration) => duration * (Speed switch
    {
        AnimationSpeed.Off => 0,
        AnimationSpeed.Fast => .5,
        _ => 1,
    });
}
