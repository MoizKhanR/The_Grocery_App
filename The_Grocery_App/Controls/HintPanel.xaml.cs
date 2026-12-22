namespace The_Grocery_App.Controls;

public partial class HintPanel : ContentView
{
    public HintPanel()
    {
        InitializeComponent();
    }

    public void Show(string Icon, string Title, string Body, bool Busy = false)
    {
        Icon_Label.Text = Icon;
        Title_Label.Text = Title;
        Body_Label.Text = Body;
        Spinner.IsVisible = Busy;
        Spinner.IsRunning = Busy;
        IsVisible = true;
    }

    public void Hide()
    {
        Spinner.IsRunning = false;
        IsVisible = false;
    }
}
