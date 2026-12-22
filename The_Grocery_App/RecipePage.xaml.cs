namespace The_Grocery_App;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

[QueryProperty(nameof(Item_Name), "ItemName")]
[QueryProperty(nameof(Item_Category), "ItemCategory")]
public partial class RecipePage : ContentPage, INotifyPropertyChanged
{
    //One HttpClient for the whole app (45 seconds, same as the old Gemini timeout)
    static readonly HttpClient Proxy_Http = new HttpClient { Timeout = TimeSpan.FromSeconds(45) };

    //What the proxy sends back
    class Proxy_Recipe_Reply
    {
        public List<RecipeItem>? items { get; set; }
        public RecipeSteps? recipe { get; set; }    //The full recipe (how to cook it) - 1.0.6
    }

    //The recipe that belongs to this list (null = none yet, card stays hidden)
    RecipeSteps? Current_Steps;

    private string _item_Category = string.Empty;
    public string? Page_Name { get; set; } = Global.Selected_Recipe_List;
    public string Item_Category
    {
        get => _item_Category;
        set
        {
            _item_Category = value;
            Add_Item_To_List(); //Fires after BOTH values are set
        }
    }
    public string Item_Name { get; set; } = string.Empty;

    private ObservableCollection<CategoryGroup> _grouped_Items_observable = new();
    public ObservableCollection<CategoryGroup> Grouped_Items_Observable
    {
        get => _grouped_Items_observable;
        set
        {
            _grouped_Items_observable.CollectionChanged -= On_Items_Changed;
            _grouped_Items_observable = value;
            _grouped_Items_observable.CollectionChanged += On_Items_Changed;
            OnPropertyChanged(nameof(Grouped_Items_Observable)); // notify the UI
            List_Is_Ready();
        }
    }

    //----- Hints: an empty list tells you what to do, a full one shows a one-time tip -----

    bool Ready = false; //Stays quiet until the saved items are in, so the hint never flashes over a full list

    void On_Items_Changed(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => Update_Hints();

    public void List_Is_Ready()
    {
        Ready = true;
        Update_Hints();
    }

    void Update_Hints()
    {
        if (!Ready)
        {
            return;
        }

        bool Is_Empty = Grouped_Items_Observable.Count == 0;

        if (!Is_Empty)
        {
            Empty_Hint.Hide();
        }
        else if (Is_Cooking)
        {
            Empty_Hint.Show("👩‍🍳", "Writing your recipe...", "This takes a few seconds. Your shopping list comes with it.", Busy: true);
        }
        else
        {
            Empty_Hint.Show("🍳", "Let's cook!", "Tap the blue button. You'll get the recipe, step by step, and everything you need to buy.");
        }

        Ingredients_Header.IsVisible = !Is_Empty;

        //Big buttons only while there's nothing here, small ones once there's a list, none while it's being written
        Generate_Recipe_Button.IsVisible = Is_Empty && !Is_Cooking;
        Add_Item_Button.IsVisible = Is_Empty && !Is_Cooking;
        Small_Buttons.IsVisible = !Is_Empty && !Is_Cooking;
        Change_Recipe_Button.Text = Current_Steps is null ? "Get Recipe" : "Change Recipe";
        Tick_Tip.Show_When(!Is_Empty && !Is_Cooking);
    }

    bool Is_Cooking = false; //True while the recipe is being written

    //Opened from "Cook something" on Home: no extra taps, just start
    public void Cook_Dish(string? Dish)
    {
        if (string.IsNullOrWhiteSpace(Dish) || Is_Cooking)
        {
            return;
        }

        AI_Prompt_Entry.Text = Dish;
        Generate_Smart_List();
    }
    public RecipePage()
	{
		InitializeComponent();
        BindingContext = this;
        Grouped_Items_Observable.CollectionChanged += On_Items_Changed;

        //The back arrow goes straight Home, not back to the search page
        Shell.SetBackButtonBehavior(this, new BackButtonBehavior
        {
            Command = new Command(async () => await Shell.Current.Navigation.PopToRootAsync())
        });

        Global.OnRecipeListChanged += OnRecipeChanged;
    }

    //Recipe list changes, we clear the Observable Collection
    private void OnRecipeChanged(string? newList)
    {
        //Save the XML before you leave foo
        Save_RecipeList_XML(Grouped_Items_Observable);
        Grouped_Items_Observable.Clear();
    }

    protected async override void OnAppearing()
    {        
        base.OnAppearing();

        //The smart list generation button & the entry is invisible by default
        Show_Prompt(false);

        //Show the "How to cook it" card if this recipe has its steps saved
        Current_Steps = RecipeSteps.Load(Global.Selected_Recipe_List);
        Show_Steps_Card();

        Update_Hints(); //The saved recipe is known now, so the small button gets the right name

        //Safety net: the buttons show up even if the saved list couldn't be opened
        Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(1), () => { if (!Ready) { List_Is_Ready(); } });
    }

    //The box where you type the dish + the Go button
    void Show_Prompt(bool Show)
    {
        Prompt_Row.IsVisible = Show;
        AI_Prompt_Entry.IsVisible = Show;
        Generate_Recipe_GO_Button.IsVisible = Show;
    }

    void Show_Steps_Card()
    {
        if (Current_Steps is null)
        {
            Steps_Card.IsVisible = false;
            return;
        }

        Steps_Title.Text = string.IsNullOrWhiteSpace(Current_Steps.title) ? (Page_Name ?? "Your recipe") : Current_Steps.title;
        Steps_Meta.Text = Current_Steps.Summary;
        Steps_Card.IsVisible = true;
    }

    async void On_Steps_Card_Tapped(object? sender, TappedEventArgs e)
    {
        if (Current_Steps is null || Global.Is_Navigating)
        {
            return;
        }

        Global.Is_Navigating = true;
        try
        {
            await Steps_Card.ScaleToAsync(0.97, 70, Easing.CubicOut);
            await Steps_Card.ScaleToAsync(1, 90, Easing.CubicOut);
            await Navigation.PushModalAsync(new RecipeStepsPage(Current_Steps, Page_Name));
        }
        catch { }
        finally
        {
            Steps_Card.Scale = 1;
            Global.Is_Navigating = false;
        }
    }
    protected override void OnDisappearing()
    {
        //Save the XML before you leave foo
        Save_RecipeList_XML(Grouped_Items_Observable);
        base.OnDisappearing();
        Global.OnRecipeListChanged -= OnRecipeChanged;
    }

    //COMMANDS
    private async void OnListsClicked(object sender, EventArgs e)
    {
        await Shell.Current.Navigation.PopToRootAsync();
    }

    private async void Add_Button_Clicked(object sender, EventArgs e)
    {
        await Add_Items_Now();
    }

    //Also used by Home, for "I'll add my own ingredients"
    public async Task Add_Items_Now()
    {
        try
        {
            //Set the page we're "coming from" when we arrive at the AddItemPage
            Global.Came_From = nameof(RecipePage);

            //((SearchBar)sender).Unfocus(); //No keyboard needed, we will navigate to the AddItemPage
            await Shell.Current.GoToAsync(nameof(AddItemPage));
        }
        catch (Exception E)
        {
            await DisplayAlertAsync("Error", $"Failed to load data: {E.Message}", "OK");
        }
    }

    //Back always goes Home (same as the Shopping List page)
    protected override bool OnBackButtonPressed()
    {
        _ = Shell.Current.Navigation.PopToRootAsync();
        return true;
    }

    private void OnGenerateSmartListButtonClicked(object sender, EventArgs e)
    {
        //Start from the recipe's own name, so nobody has to type the dish twice
        if (string.IsNullOrWhiteSpace(AI_Prompt_Entry.Text))
        {
            AI_Prompt_Entry.Text = Page_Name;
        }

        Show_Prompt(true);
    }

    //Small button at the bottom: opens the box (tap again to close it)
    private void On_Change_Recipe_Clicked(object sender, EventArgs e)
    {
        if (Prompt_Row.IsVisible)
        {
            Show_Prompt(false);
            return;
        }

        OnGenerateSmartListButtonClicked(sender, e);
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(120), () => AI_Prompt_Entry.Focus()); //The box is at the top, the button at the bottom: take them there
    }

    private async void OnGoButtonClicked(object sender, EventArgs e)
    {
        if (string.IsNullOrWhiteSpace(AI_Prompt_Entry.Text))
        {
            return;
        }

        //A new recipe replaces the list, so ask first
        if (Grouped_Items_Observable.Count > 0 &&
            !await DisplayAlertAsync("Replace this list?", "The new recipe comes with its own ingredients. The ones here now will be replaced.", "Replace", "Keep it"))
        {
            return;
        }

        Generate_Smart_List();
    }

    //"You've used your 3 free recipes". True = they're PRO now, carry on
    async Task<bool> Offer_Pro()
    {
        bool Go = await DisplayAlertAsync("Daily limit reached",
            $"You've used your {Global.Free_Recipes_Per_Day} free recipes today. Go PRO for unlimited.",
            "Go PRO", "Maybe later");

        if (Go)
        {
            await ProPrompt.Show(this);
        }

        return Global.Is_Premium;
    }

    private async void Generate_Smart_List()
    {
        string User_Prompt = AI_Prompt_Entry.Text;

        if (string.IsNullOrWhiteSpace(User_Prompt))
        {
            return;
        }

        //Gating
        if (!Global.Can_Generate_Recipe())
        {
            if (!await Offer_Pro())
            {
                return;
            }
        }

        bool Try_Again = false; //Went PRO halfway through? Then carry on with the same dish

        Generate_Recipe_GO_Button.IsEnabled = false;
        Generate_Recipe_GO_Button.Text = "Generating...";
        Add_Item_Button.IsEnabled = false;
        Generate_Recipe_Button.IsEnabled = false;
        AI_Prompt_Entry.IsEnabled = false;
        Is_Cooking = true;
        Update_Hints();

        try
        {
            //Ask OUR proxy (Cloudflare Worker) - it holds the Gemini key + the prompt, the app only sends the dish + the catalog
            string The_Catalog_String = BuildCatalogPrompt();

            string Request_JSON = JsonSerializer.Serialize(new
            {
                recipe = User_Prompt,
                catalog = The_Catalog_String,
                device = await Global.Get_Device_Id(),
                free = !Global.Is_Premium,                      //The proxy counts the free ones too (a reinstall doesn't reset it)
                day = DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                steps = true    //Also send back the full recipe (ingredients with amounts + steps)
            });

            using var The_Request = new HttpRequestMessage(HttpMethod.Post, Global.Proxy_Url)
            {
                Content = new StringContent(Request_JSON, Encoding.UTF8, "application/json")
            };
            The_Request.Headers.Add("X-App-Token", Secrets.App_Token);

            HttpResponseMessage The_Response;

            try
            {
                The_Response = await Proxy_Http.SendAsync(The_Request);
            }
            catch (TaskCanceledException)
            {
                await DisplayAlertAsync("Timeout", "AI didn't respond. Try again in a moment.", "OK");
                return;
            }

            //402 = this phone already used today's free recipes (the app was reinstalled, for example)
            if (The_Response.StatusCode == HttpStatusCode.PaymentRequired)
            {
                Try_Again = await Offer_Pro();
                return;
            }

            //429 = daily limit reached, 503 = Gemini is overloaded right now
            if (The_Response.StatusCode == HttpStatusCode.TooManyRequests || The_Response.StatusCode == HttpStatusCode.ServiceUnavailable)
            {
                await DisplayAlertAsync("Kitchen's busy", "Our AI chef is swamped right now. Try again in a little while, or add items manually.", "OK");
                return;
            }

            if (!The_Response.IsSuccessStatusCode)
            {
                await DisplayAlertAsync("Hmm", "Couldn't build the list right now. Check your internet and try again.", "OK");
                return;
            }

            string JSON = (await The_Response.Content.ReadAsStringAsync()).Trim();

            //The proxy answers { "items": [ { "name": "...", "category": "..." } ] }
            var Proxy_Reply = JsonSerializer.Deserialize<Proxy_Recipe_Reply>(JSON);
            var Recipe_Items = Proxy_Reply?.items;

            if (Recipe_Items == null || Recipe_Items.Count == 0)
            {
                await DisplayAlertAsync("Hmm", "No ingredients found. Try describing your recipe differently.", "OK");
                return;
            }

            //Only now replace the old list (a failed request used to leave the recipe empty)
            Grouped_Items_Observable.Clear();
            Global.Grouped_Items_Master_List = new List<CategoryGroup>();

            //Keep the full recipe with the list, and show its card
            Current_Steps = Proxy_Reply?.recipe is { steps.Count: > 0 } ? Proxy_Reply.recipe : null;
            RecipeSteps.Save(Global.Selected_Recipe_List, Current_Steps);
            Show_Steps_Card();

            //Convert to UIShoppingItems and add to CollectionView
            foreach (var recipe in Recipe_Items)
            {
                var Master_Item = Global.Master_List.FirstOrDefault(i => i.UI_Name == recipe.name);

                var new_Item = new UIShoppingItem
                {
                    UI_Name = recipe.name,
                    Category_Name = recipe.category,
                    UI_Sizes = new ObservableCollection<string>(Master_Item?.UI_Sizes ?? Enumerable.Empty<string>()),
                    UI_Qualities = new ObservableCollection<string>(Master_Item?.UI_Qualities ?? Enumerable.Empty<string>()),
                    Picker_Visibility = true
                };

                //Find or create the category group
                var Group = Grouped_Items_Observable.FirstOrDefault(g => g.Category_Name == recipe.category);
                if (Group == null)
                {
                    Group = new CategoryGroup(recipe.category);
                    Grouped_Items_Observable.Add(Group);
                }

                //Don't add duplicates
                if (!Group.Any(item => item.UI_Name == recipe.name))
                {
                    Group.Add(new_Item);
                    await Task.Delay(300); //Small delay to allow UI to update smoothly
                }

            }

            //Keep the master in sync, like every other path does
            Global.Grouped_Items_Master_List = Grouped_Items_Observable.ToList();

            //Save the XML
            Save_RecipeList_XML(Grouped_Items_Observable);

            //Register the recipe generation in the global to track usage
            Global.Register_Recipe_Generation();
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync("Error", ex.Message, "OK");
        }
        finally
        {
            Generate_Recipe_GO_Button.IsEnabled = true;
            Generate_Recipe_GO_Button.Text = "Go";
            AI_Prompt_Entry.IsEnabled = true;
            Show_Prompt(false);
            Is_Cooking = false;
            Update_Hints();

            Add_Item_Button.IsEnabled = true;
            Generate_Recipe_Button.IsEnabled = true;

            if (Try_Again)
            {
                Generate_Smart_List();
            }
        }
    }   
    //Helper functions
    private string BuildCatalogPrompt()
    {
        try
        {
            var Grouped = Global.Master_List
                .GroupBy(item => item.Category_Name)
                .OrderBy(g => g.Key);

            // Build a string representation of the catalog for the prompt
            var Catalog_String = new StringBuilder();

            foreach (var Group in Grouped)
            {
                var itemNames = Group.Select(i => i.UI_Name);
                Catalog_String.AppendLine($"{Group.Key}: {string.Join(", ", itemNames)}");
            }

            return Catalog_String.ToString();
        }
        catch (Exception Ex) { return Ex.Message; }
        
    }

    //Add items manually

    public void Add_Item_To_List()
    {
        if (string.IsNullOrEmpty(Item_Name) || string.IsNullOrEmpty(Item_Category))
        {
            return;
        }

        //Search the Master List for the Category Group, if it doesn't exist, create it and add it to the Master List
        var Group = Global.Grouped_Items_Master_List.FirstOrDefault(g => g.Category_Name == Item_Category);

        if (Group == null)
        {
            Group = new CategoryGroup(Item_Category);
            Global.Grouped_Items_Master_List.Add(Group);   // add into what's on screen
        }

        //Now check to see if the Item_Name already exists in the Group, if it does, don't add it again
        bool? Item_Exists = Group?.Any(item => item.UI_Name == Item_Name) ?? false;

        if (Item_Exists is false && Group is not null)
        {

            var Master_Item = Global.Master_List.FirstOrDefault(i => i.UI_Name == Item_Name);

            var new_Item = new UIShoppingItem
            {
                UI_Name = Item_Name,
                UI_Sizes = new ObservableCollection<string>(Master_Item?.UI_Sizes ?? Enumerable.Empty<string>()),
                UI_Qualities = new ObservableCollection<string>(Master_Item?.UI_Qualities ?? Enumerable.Empty<string>()),
                Category_Name = Item_Category,
                Picker_Visibility = true,
            };

            Group.Add(new_Item);

        }

        //Update the Grouped_Items_Observable collection to reflect the changes in the Master List
        Grouped_Items_Observable = new ObservableCollection<CategoryGroup>(Global.Grouped_Items_Master_List);

        //Save the XML
        Save_RecipeList_XML(Grouped_Items_Observable);
    }

    //Save the list & name it as Global.Selected_Shopping_List + "_RecipeList" + ".xml"
    public void Save_RecipeList_XML(ObservableCollection<CategoryGroup> Grouped_Items_Observable)
    {
        try
        {
            /*  Grouped_Items_Observable.Select(group =>  // group = CategoryGroup
                group.Select(item =>                  // item = UIShoppingItem
                    item.UI_Name                      // UIShoppingItem HAS UI_Name
                                 )
                            ) */

            XDocument Save_Doc = new XDocument(
                    new XElement("RecipeList",
                        Grouped_Items_Observable.Select(group =>
                            new XElement("Category",
                                new XAttribute("name", group.Category_Name ?? ""),
                                group.Select(item =>
                                    new XElement("Item",
                                        new XAttribute("name", item.UI_Name ?? ""),
                                        new XAttribute("size", item.Selected_Size ?? ""),
                                        new XAttribute("quality", item.Selected_Quality ?? ""),
                                        new XAttribute("quantity", item.Selected_Quantity ?? ""),
                                        new XAttribute("is_bought", item.Is_Bought.ToString() ?? "")
                                    )
                                )
                            )
                        )
                    )
                );

            //Save the XML document to a file
            string File_Path = Path.Combine(FileSystem.AppDataDirectory, $"{Global.Selected_Recipe_List}_RecipeList.xml");

            Save_Doc.Save(File_Path);

        }
        catch (Exception E)
        {
            Shell.Current.CurrentPage.DisplayAlertAsync("Error", $"Failed to save data: {E.Message}", "OK");
        }
    }

    public void Load_RecipeList_XML(string File_Path, ObservableCollection<CategoryGroup> Grouped_Items_Observable)
    {
        try
        {
            XDocument? Load_Doc = XDocument.Load(File_Path);
            var Doc_Root = Load_Doc?.Root;

            if (Doc_Root is null)
            {
                return;
            }

            foreach (var Category_Element in Doc_Root.Elements("Category"))
            {
                string? Category_Name = Category_Element.Attribute("name")?.Value;

                if (Category_Name == null)
                {
                    continue;
                }

                // Find or create the group
                var Group = Grouped_Items_Observable.FirstOrDefault(g => g.Category_Name == Category_Name);

                if (Group == null)
                {
                    Group = new CategoryGroup(Category_Name);
                    Grouped_Items_Observable.Add(Group);
                }

                // Add items to the group
                foreach (var Item_Element in Category_Element.Elements("Item"))
                {
                    //Get the Item from the Master List to populate the Sizes and Qualities in the UIShoppingItem
                    var Master_Item = Global.Master_List.FirstOrDefault(The_Item => The_Item.UI_Name == Item_Element.Attribute("name")?.Value);

                    Group.Add(new UIShoppingItem
                    {
                        UI_Name = Item_Element.Attribute("name")?.Value,
                        UI_Sizes = new ObservableCollection<string>(Master_Item?.UI_Sizes ?? Enumerable.Empty<string>()),
                        UI_Qualities = new ObservableCollection<string>(Master_Item?.UI_Qualities ?? Enumerable.Empty<string>()),
                        Selected_Size = Item_Element.Attribute("size")?.Value,
                        Selected_Quality = Item_Element.Attribute("quality")?.Value,
                        Selected_Quantity = Item_Element.Attribute("quantity")?.Value,
                        Is_Bought = bool.Parse(Item_Element.Attribute("is_bought")?.Value ?? "false"),
                        Category_Name = Category_Name
                    });
                }
            }
        }
        catch (Exception E)
        {
            Shell.Current.CurrentPage.DisplayAlertAsync("Error", $"Failed to load data: {E.Message}", "OK");
        }
    }

    async void OnHelpClicked(object? sender, EventArgs e)
    {
        await HelpInfo.Show(this);
    }

}