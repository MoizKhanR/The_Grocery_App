namespace The_Grocery_App.Controls;

public partial class TipCard : ContentView
{
    //Remembers that this tip was dismissed. Two cards with the same key count as the same tip.
    public string Key { get; set; } = "Tip";

    public string Text
    {
        get => Tip_Label.Text;
        set => Tip_Label.Text = value;
    }

    public TipCard()
    {
        InitializeComponent();
    }

    //The page says when the tip makes sense (for example: only once there are items to tick)
    public void Show_When(bool Makes_Sense)
    {
        IsVisible = Makes_Sense && !Preferences.Default.Get(Key, false);
    }

    void On_Got_It_Tapped(object? sender, TappedEventArgs e)
    {
        Preferences.Default.Set(Key, true);
        IsVisible = false;
    }
}
