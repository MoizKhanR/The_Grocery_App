namespace The_Grocery_App;

//Cortana: shows the full recipe (ingredients with amounts + numbered steps + a tip). Opened from the card on the Recipe page.
public partial class RecipeStepsPage : ContentPage
{
    public string Recipe_Title { get; }
    public string Time_Text { get; }
    public string Servings_Text { get; }
    public string Steps_Count_Text { get; }
    public string Recipe_Tip { get; }
    public bool Has_Time { get; }
    public bool Has_Servings { get; }
    public bool Has_Tip { get; }
    public List<string> Ingredients { get; }
    public List<Cooking_Step> Steps { get; }

    public RecipeStepsPage(RecipeSteps The_Recipe, string? Fallback_Title)
    {
        Recipe_Title = string.IsNullOrWhiteSpace(The_Recipe.title) ? (Fallback_Title ?? "Your recipe") : The_Recipe.title;
        Time_Text = $"⏱  {The_Recipe.time}";
        Servings_Text = $"🍽  Serves {The_Recipe.servings}";
        Steps_Count_Text = $"📋  {The_Recipe.steps.Count} step{(The_Recipe.steps.Count == 1 ? "" : "s")}";
        Recipe_Tip = The_Recipe.tip;
        Has_Time = !string.IsNullOrWhiteSpace(The_Recipe.time);
        Has_Servings = !string.IsNullOrWhiteSpace(The_Recipe.servings);
        Has_Tip = !string.IsNullOrWhiteSpace(The_Recipe.tip);
        Ingredients = The_Recipe.ingredients;
        Steps = The_Recipe.steps.Select((Text, i) => new Cooking_Step { Number = i + 1, Text = Text }).ToList();

        InitializeComponent();
        BindingContext = this;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        try { DeviceDisplay.Current.KeepScreenOn = true; } catch { }
    }

    protected override void OnDisappearing()
    {
        try { DeviceDisplay.Current.KeepScreenOn = false; } catch { }
        base.OnDisappearing();
    }

    void On_Step_Tapped(object? sender, TappedEventArgs e)
    {
        if (sender is BindableObject { BindingContext: Cooking_Step The_Step })
        {
            The_Step.Is_Done = !The_Step.Is_Done;
        }
    }

    async void On_Close_Tapped(object? sender, TappedEventArgs e)
    {
        try { await Navigation.PopModalAsync(); } catch { }
    }
}
