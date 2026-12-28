namespace DeviceBatteryMonitor.App.ViewModels;

/// <summary>
/// Элемент выпадающего списка с человекочитаемым ToString(), чтобы кастомный ControlTemplate ComboBox всегда показывал текст.
/// </summary>
public sealed record SelectOption<T>(T Key, string Value)
{
    public override string ToString() => Value;
}
