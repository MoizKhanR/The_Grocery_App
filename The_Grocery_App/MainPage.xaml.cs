using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Windows.Input;
using System.Xml.Linq;
using static System.Net.Mime.MediaTypeNames;

namespace The_Grocery_App
{
    
    public partial class MainPage : ContentPage
    {
        public ObservableCollection<UIShoppingItem> UI_Grocery_List_Names { get; set; } = new();
        public ObservableCollection<UIShoppingItem> UI_Recipe_List_Names { get; set; } = new();
        public string List_Name { get; set; } = string.Empty;

        public MainPage()
        {
            InitializeComponent();
            BindingContext = this;

            //iOS doesn't grow a list box when items are added/removed, so nudge it to re-measure
            UI_Grocery_List_Names.CollectionChanged += (s, e) => { Update_Starter(); Refresh_List_Size(Grocery_List_Collection_View); };
            UI_Recipe_List_Names.CollectionChanged += (s, e) => { Update_Starter(); Refresh_List_Size(Recipes_List_Collection_View); };
        }

        //----- Starter screen: two big buttons for people who have nothing yet -----

        bool Lists_Loaded = false; //Don't decide anything until the saved lists are in

        static bool Is_Header(UIShoppingItem Row) => Row.Item_Font_Attributes == FontAttributes.Bold;

        void Update_Starter()
        {
            if (!Lists_Loaded) return;

            bool Nothing_Yet = UI_Grocery_List_Names.All(Is_Header) && UI_Recipe_List_Names.All(Is_Header);

            Starter_Panel.IsVisible = Nothing_Yet;
            Grocery_List_Collection_View.IsVisible = !Nothing_Yet;
            Recipes_List_Collection_View.IsVisible = !Nothing_Yet;
        }

        private async void On_Cook_Tapped(object? sender, TappedEventArgs e)
        {
            string? Dish = await DisplayPromptAsync("What are you cooking?", "Type any dish. We'll write the recipe and the shopping list.",
                "Let's cook", "Cancel", "e.g. Chicken biryani for 4", 60);

            Create_And_Open(Dish, Is_Recipe: true, Cook_Now: true);
        }

        private async void On_Shop_Tapped(object? sender, TappedEventArgs e)
        {
            string? Name = await DisplayPromptAsync("Name your list", "You can make as many as you like.",
                "Create", "Cancel", "e.g. Weekly Shop", 60, initialValue: "Weekly Shop");

            Create_And_Open(Name, Is_Recipe: false, Cook_Now: false);
        }

        private void On_Try_Dish_Tapped(object? sender, TappedEventArgs e) =>
            Create_And_Open(e.Parameter as string, Is_Recipe: true, Cook_Now: true);

        //Adds the list (or finds it, if that name is already there), saves it and opens it right away
        void Create_And_Open(string? Name, bool Is_Recipe, bool Cook_Now)
        {
            //The name becomes a file name, so no slashes
            Name = Name?.Replace('/', ' ').Replace('\\', ' ').Trim();
            if (string.IsNullOrEmpty(Name) || Global.Is_Navigating) return;

            var Names = Is_Recipe ? UI_Recipe_List_Names : UI_Grocery_List_Names;
            var The_List = Names.FirstOrDefault(Row => !Is_Header(Row) && string.Equals(Row.UI_Name, Name, StringComparison.OrdinalIgnoreCase));

            if (The_List is null)
            {
                The_List = new UIShoppingItem { UI_Name = Name, Picker_Visibility = false };
                Names.Add(The_List);

                if (Is_Recipe)
                {
                    Global.Recipe_List_Names.Add(Name);
                    Save_RecipeList_Names_XML(UI_Recipe_List_Names);
                }
                else
                {
                    Global.Shopping_List_Names.Add(Name);
                    Save_ShoppingList_Names_XML(UI_Grocery_List_Names);
                }

                Global.Cook_Now = Cook_Now; //The Recipe page starts cooking as soon as it opens
            }

            (Is_Recipe ? The_List.Main_Recipes_Tap_Command : The_List.Main_ShoppingList_Tap_Command).Execute(null);
        }

        protected async override void OnAppearing()
        {
            try
            {
                base.OnAppearing();

                if (Global.Master_Loaded is false)
                {

                    using var The_Stream = await FileSystem.OpenAppPackageFileAsync("GroceryCatalog.xml");

                    Global.The_Doc = XDocument.Load(The_Stream); //The entire XML is loaded
                    Global.The_Master_Catalog = Populate_Grocery_Database(Global.The_Doc); //XML stored inside memory variable
                    Global.Master_List = Populate_Master_List(); //UIShoppingItem Master List is populated (used for searching items when adding to shopping lists)

                    Global.Master_Loaded = true; //Loaded & will not load again
                }

                //Save_ShoppingList_Names_XML(UI_Grocery_List_Names);
                //Populate Headers (add exceptions so that they are not duplicated when navigating back and forth between pages)
                if (UI_Grocery_List_Names.Any(x => x.UI_Name == "Shopping Lists") is false &&
                    UI_Recipe_List_Names.Any(x => x.UI_Name == "Recipes") is false)
                {
                    UI_Grocery_List_Names.Add(new UIShoppingItem { UI_Name = "Shopping Lists", BackColor = Colors.ForestGreen, Picker_Visibility = false, Item_Font_Attributes = FontAttributes.Bold });
                    UI_Recipe_List_Names.Add(new UIShoppingItem { UI_Name = "Recipes", BackColor = Colors.ForestGreen, Picker_Visibility = false, Item_Font_Attributes = FontAttributes.Bold });
                }

                //Load the Shopping/Recipe Lists from the XML file (if it exists)
                string ShoppingList_File_Path = Path.Combine(FileSystem.AppDataDirectory, $"ShoppingLists.xml");
                string RecipeList_File_Path = Path.Combine(FileSystem.AppDataDirectory, $"RecipeLists.xml");

                if (File.Exists(ShoppingList_File_Path))
                {
                    Load_ShoppingList_Names_XML(ShoppingList_File_Path, UI_Grocery_List_Names);                    
                }

                if (File.Exists(RecipeList_File_Path))
                {
                    Load_RecipeList_Names_XML(RecipeList_File_Path, UI_Recipe_List_Names);              
                }

                Lists_Loaded = true;
                Update_Starter();
            }
            catch (Exception ex) 
            {
                await DisplayAlertAsync("Error", $"Failed to load data: {ex.Message}", "OK");
                Global.Master_Loaded = false; //In case of an exception or crash, we must reload the master list
            }
            
        }

        private async void Banner_AdFailedToLoad(object sender, EventArgs e)
        {
            await DisplayAlertAsync("AD FAILED", e?.ToString() ?? "null", "OK");
        }

        private async void Banner_AdLoaded(object sender, EventArgs e)
        {
            await DisplayAlertAsync("AD LOADED", "Success", "OK");
        }

        private async void OnCounterClicked(object? sender, EventArgs e)
        {
            try
            {
                //Acquire the name of the shopping list from the entry field, if it is NULL, return

                if (List_Name_Entry.Text == null || List_Name_Entry.Text.Trim() == "")
                {
                    await DisplayAlertAsync("Give it a name first", "Type a name in the box, like Weekly Shop or Pizza, then tap Add.", "OK");
                    return;
                }

                //Ask in plain words what this is going to be
                const string A_List = "🛒 Shopping list (I'll add the items)";
                const string A_Recipe = "🍳 Recipe (write it for me)";

                string Name = List_Name_Entry.Text.Trim();
                string action = await DisplayActionSheetAsync($"What is \"{Name}\"?", "Cancel", null, A_List, A_Recipe);

                if (action != A_List && action != A_Recipe) return;

                List_Name_Entry.Text = ""; //Clear the entry field
                Create_And_Open(Name, Is_Recipe: action == A_Recipe, Cook_Now: false);

                SemanticScreenReader.Announce(CounterBtn.Text);
            }
            catch(Exception ex)
            {
                await DisplayAlertAsync("Error", $"Failed to add shopping list: {ex.Message}", "OK");
            }
        }

           
        //Get ALL Categories from the XDocument
        public List<string?> Get_Category_Names(XDocument The_Doc)
        {
            List<string?> Cats = new List<string?>(); //List of Categories
            XElement? The_Catalog = The_Doc.Root; //Extract elements from the XDocument (Entire XML)
            var Categories = The_Catalog?.Elements("Category"); //Extract the Categories Elements

            //Loop through the elements and get Category names
            foreach(var Category in Categories ?? Enumerable.Empty<XElement>())
            {
                Cats.Add(Category.Attribute("name")?.Value);
            }

            return Cats;
        }

        //Get Items under a specific Category
        public List<string?> Get_Item_Names(XDocument The_Doc, string Category_Name)
        {
            List<string?> Items_List = new List<string?>();

            XElement? The_Catalog = The_Doc.Root;
            var The_Category = The_Catalog?.Elements("Category").FirstOrDefault(c => c.Attribute("name")?.Value == Category_Name);

            if (The_Category != null)
            {
                var Items_Catalog = The_Category.Elements("Item");

                foreach (var Item in Items_Catalog)
                {
                    Items_List.Add(Item.Attribute("name")?.Value);
                }
            }

            return Items_List;
        }

        //Read ALL Sizes of a specific Item

        public List<string?> Get_Item_Sizes(XDocument The_Doc, string Item_Name)
        {
            List<string?> Item_Sizes_List = new List<string?>();
            XElement? The_Catalog = The_Doc.Root;

            var The_Item = The_Catalog?.Elements("Category")
                                       .Elements("Item").FirstOrDefault(i => i.Attribute("name")?.Value == Item_Name);

            if (The_Item != null)
            {
                var Item_Sizes_Catalog = The_Item.Elements("Sizes").Elements("Size");
                
                foreach(var Item in Item_Sizes_Catalog)
                {
                    Item_Sizes_List.Add(Item.Attribute("value")?.Value);
                }
               

               
            }

            return Item_Sizes_List;
        }

        //Read ALL Qualities of a specific Item

        public List<string?> Get_Item_Qualities(XDocument The_Doc, string Item_Name)
        {
            List<string?> Item_Qualities_List = new List<string?>();
            XElement? The_Catalog = The_Doc.Root;

            var The_Item = The_Catalog?.Elements("Category")
                                       .Elements("Item").FirstOrDefault(i => i.Attribute("name")?.Value == Item_Name);

            if (The_Item != null)
            {
                var Item_Qualities_Catalog = The_Item.Elements("Qualities").Elements("Quality");

                foreach (var Item in Item_Qualities_Catalog)
                {
                    Item_Qualities_List.Add(Item.Attribute("value")?.Value);
                }
            }

            return Item_Qualities_List;
        }


        //A powerful function that populates the memory variable with the entire grocery catalog
        public Grocery Populate_Grocery_Database(XDocument The_Doc)
        {
            Grocery The_Master_Catalog = new Grocery();
            
            List<string?> Category_Names = new List<string?>();
            List<string?> Item_Names = new List<string?>();    

            //Acquire the data and populate The Master Catalog

            //Category Names
            Category_Names = Get_Category_Names(The_Doc);

            //Traverse through the values that have been read and populate the Master Catalog accordingly

            foreach (string? Category in Category_Names)
            {
                Category Category_Catalog = new Category(); //MUST be a new object each iteration (will be referenced)

                if (Category != null)
                {                   
                    Category_Catalog.Name = Category;
                    Item_Names = Get_Item_Names(The_Doc, Category);

                    foreach(string? Item_Name in Item_Names)
                    {
                        Item Items_Catalog = new Item(); //MUST be a new object each iteration (will be referenced)

                        if (Item_Name != null)
                        {
                            Items_Catalog.ItemName = Item_Name;
                            Items_Catalog.ItemCategory = Category;

                            //These will be referenced, hence should be a new object each iteration
                            List<string?> Item_Qualities = new List<string?>(Get_Item_Qualities(The_Doc, Item_Name));
                            List<string?> Item_Sizes = new List<string?>(Get_Item_Sizes(The_Doc, Item_Name));

                            //Insert the respective lists into the Items Catalog
                            Items_Catalog.Sizes = Item_Sizes;
                            Items_Catalog.Qualities = Item_Qualities;
                        }

                        //Add the Item Catalog to list of items inside the Categories Catalog
                        Category_Catalog.Items.Add(Items_Catalog);                     
                    }

                    //Add the Category Catalog to list of Categories inside the Master Catalog
                    The_Master_Catalog.Categories.Add(Category_Catalog);
                }
            }       

            return The_Master_Catalog;
        }

        //Generate a SAVE file for the shopping list NAMES in XML format
        public void Save_ShoppingList_Names_XML(ObservableCollection<UIShoppingItem> Shopping_List_Names)
        {
            try
            {
                XDocument Save_Doc = new XDocument(
                        new XElement("ShoppingLists", 
                            Shopping_List_Names.Where(item => item.UI_Name != null 
                                                      && item.UI_Name != "Shopping Lists").Select(item => 
                                new XElement("ShoppingList",
                                  new XAttribute("name", item.UI_Name!)
                                  )
                                )
                            )
                        );

                //Save the XML document to a file
                string File_Path = Path.Combine(FileSystem.AppDataDirectory, $"ShoppingLists.xml");
                
                Save_Doc.Save(File_Path);          

            }
            catch (Exception E)
            {
                Shell.Current.CurrentPage.DisplayAlertAsync("Error", $"Failed to save data: {E.Message}", "OK");
            }
        }

        public void Load_ShoppingList_Names_XML(string File_Path, ObservableCollection<UIShoppingItem> Shopping_List_Names)
        {
            try
            {
                XDocument? Load_Doc = XDocument.Load(File_Path);

                var Doc_Root = Load_Doc?.Root;

                if (Doc_Root is null)
                {
                    // nothing to load or malformed document
                    return;
                }

                foreach(var Element in Doc_Root.Elements("ShoppingList"))
                {
                    string? Name = Element.Attribute("name")?.Value;

                    if(Name != null && !Shopping_List_Names.Any(item => item.UI_Name == Name))
                    {
                        Shopping_List_Names.Add(new UIShoppingItem { UI_Name = Name, Picker_Visibility = false });
                    }
                }


            }
            catch (Exception E)
            {
                Shell.Current.CurrentPage.DisplayAlertAsync("Error", $"Failed to load data: {E.Message}", "OK");
            }
        }

        //Generate a SAVE file for the shopping list NAMES in XML format
        public void Save_RecipeList_Names_XML(ObservableCollection<UIShoppingItem> Recipe_List_Names)
        {
            try
            {
                XDocument Save_Doc = new XDocument(
                        new XElement("RecipeLists",
                            Recipe_List_Names.Where(item => item.UI_Name != null
                                                      && item.UI_Name != "Recipe Lists").Select(item =>
                                new XElement("RecipeList",
                                  new XAttribute("name", item.UI_Name!)
                                  )
                                )
                            )
                        );

                //Save the XML document to a file
                string File_Path = Path.Combine(FileSystem.AppDataDirectory, $"RecipeLists.xml");

                Save_Doc.Save(File_Path);

            }
            catch (Exception E)
            {
                Shell.Current.CurrentPage.DisplayAlertAsync("Error", $"Failed to save data: {E.Message}", "OK");
            }
        }

        public void Load_RecipeList_Names_XML(string File_Path, ObservableCollection<UIShoppingItem> Recipe_List_Names)
        {
            try
            {
                XDocument? Load_Doc = XDocument.Load(File_Path);

                var Doc_Root = Load_Doc?.Root;

                if (Doc_Root is null)
                {
                    // nothing to load or malformed document
                    return;
                }

                foreach (var Element in Doc_Root.Elements("RecipeList"))
                {
                    string? Name = Element.Attribute("name")?.Value;

                    if (Name != null && !Recipe_List_Names.Any(item => item.UI_Name == Name))
                    {
                        Recipe_List_Names.Add(new UIShoppingItem { UI_Name = Name, Picker_Visibility = false });
                    }
                }


            }
            catch (Exception E)
            {
                Shell.Current.CurrentPage.DisplayAlertAsync("Error", $"Failed to load data: {E.Message}", "OK");
            }
        }
        //Populate the UIShoppingItem Master List
        public List<UIShoppingItem> Populate_Master_List()
        {
            List<UIShoppingItem> The_Master_List = new List<UIShoppingItem>();

            foreach(var Category in Global.The_Master_Catalog.Categories)
            {
                foreach(var Item in Category.Items)
                {              
                    The_Master_List.Add(new UIShoppingItem
                    {
                        Category_Name = Category.Name,
                        UI_Name = Item.ItemName,
                        UI_Sizes = new ObservableCollection<string>(Item.Sizes.Where(size => size != null).Select(size => size!)),
                        UI_Qualities = new ObservableCollection<string>(Item.Qualities.Where(quality => quality != null).Select(quality => quality!)),                 
                        Picker_Visibility = false,
                        BackColor = Colors.White
                    });
                }
            }

            return The_Master_List;
        }

        //Re-measure a list so new rows show (now, and again once iOS has laid the row out)
        void Refresh_List_Size(CollectionView The_List)
        {
            Dispatcher.Dispatch(() => ((IView)The_List).InvalidateMeasure());
            Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(120), () => ((IView)The_List).InvalidateMeasure());
        }

        async void OnHelpClicked(object? sender, EventArgs e)
        {
            await HelpInfo.Show(this);
        }
    }
}
