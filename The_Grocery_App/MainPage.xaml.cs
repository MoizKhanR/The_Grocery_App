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

        public MainPage()
        {
            InitializeComponent();
            BindingContext = this;

            //Every time something is added or deleted, the page decides what to show
            UI_Grocery_List_Names.CollectionChanged += (s, e) => Update_Home();
            UI_Recipe_List_Names.CollectionChanged += (s, e) => Update_Home();
        }

        bool Lists_Loaded = false; //Don't decide anything until the saved lists are in

        //Same Home for everyone: big buttons while there is nothing yet, small ones once there are lists below them
        void Update_Home()
        {
            if (Lists_Loaded is false)
            {
                return;
            }

            bool Has_Recipes = UI_Recipe_List_Names.Count > 0;
            bool Has_Shopping_Lists = UI_Grocery_List_Names.Count > 0;
            bool Nothing_Yet = Has_Recipes is false && Has_Shopping_Lists is false;

            Big_Buttons.IsVisible = Nothing_Yet;
            Small_Buttons.IsVisible = !Nothing_Yet;
            Recipes_Section.IsVisible = Has_Recipes;
            Shopping_Section.IsVisible = Has_Shopping_Lists;
        }

        //"Cook something"
        private async void On_Cook_Tapped(object? sender, TappedEventArgs e)
        {
            try
            {
                string? Dish = Clean_Name(await DisplayPromptAsync("What are you cooking?", "Type any dish.", "Next", "Cancel", "e.g. Chicken biryani for 4", 60));

                if (string.IsNullOrEmpty(Dish))
                {
                    return;
                }

                //Already have this one? Just open it
                if (Find_List(UI_Recipe_List_Names, Dish) is not null)
                {
                    Create_And_Open(Dish, true);
                    return;
                }

                const string Write_It = "✨ Write it for me";
                const string My_Own = "✏️ I'll add my own ingredients";

                string Action = await DisplayActionSheetAsync($"How do you want to make \"{Dish}\"?", "Cancel", null, Write_It, My_Own);

                if (Action == Write_It)
                {
                    Global.Cook_Now = true; //The Recipe page starts writing as soon as it opens
                    Create_And_Open(Dish, true);
                }

                if (Action == My_Own)
                {
                    Global.Add_Now = true; //The Recipe page goes straight to the search
                    Create_And_Open(Dish, true);
                }
            }
            catch (Exception ex)
            {
                await DisplayAlertAsync("Error", $"Failed to add recipe: {ex.Message}", "OK");
            }
        }

        //"Make a list"
        private async void On_Shop_Tapped(object? sender, TappedEventArgs e)
        {
            try
            {
                //Suggest a name, unless it's already taken
                string Suggestion = "Weekly Shop";

                if (Find_List(UI_Grocery_List_Names, Suggestion) is not null)
                {
                    Suggestion = "";
                }

                string? Name = Clean_Name(await DisplayPromptAsync("Name your list", "You can make as many as you like.", "Create", "Cancel", "e.g. Weekly Shop", 60, initialValue: Suggestion));

                if (string.IsNullOrEmpty(Name))
                {
                    return;
                }

                Create_And_Open(Name, false);
            }
            catch (Exception ex)
            {
                await DisplayAlertAsync("Error", $"Failed to add shopping list: {ex.Message}", "OK");
            }
        }

        //One of the "tap one and watch" dishes
        private void On_Try_Dish_Tapped(object? sender, TappedEventArgs e)
        {
            if (e.Parameter is string Dish)
            {
                Global.Cook_Now = true;
                Create_And_Open(Dish, true);
            }
        }

        //The name becomes a file name, so no slashes
        string? Clean_Name(string? Name)
        {
            return Name?.Replace('/', ' ').Replace('\\', ' ').Trim();
        }

        UIShoppingItem? Find_List(ObservableCollection<UIShoppingItem> Names, string Name)
        {
            return Names.FirstOrDefault(x => string.Equals(x.UI_Name, Name, StringComparison.OrdinalIgnoreCase));
        }

        //Adds the list (unless that name is already there), saves it and opens it right away
        void Create_And_Open(string Name, bool Is_Recipe)
        {
            if (Global.Is_Navigating)
            {
                Global.Cook_Now = false;
                Global.Add_Now = false;
                return;
            }

            if (Is_Recipe)
            {
                UIShoppingItem? The_Recipe = Find_List(UI_Recipe_List_Names, Name);

                if (The_Recipe is null)
                {
                    The_Recipe = new UIShoppingItem { UI_Name = Name, Picker_Visibility = false };
                    Global.Recipe_List_Names.Add(Name); //Name added to the memory variable
                    UI_Recipe_List_Names.Add(The_Recipe); //Name added to the observable collection, which will automatically update the UI
                    Save_RecipeList_Names_XML(UI_Recipe_List_Names); //Generate the XML file for the recipe list names
                }

                The_Recipe.Main_Recipes_Tap_Command.Execute(null);
            }
            else
            {
                UIShoppingItem? The_List = Find_List(UI_Grocery_List_Names, Name);

                if (The_List is null)
                {
                    The_List = new UIShoppingItem { UI_Name = Name, Picker_Visibility = false };
                    Global.Shopping_List_Names.Add(Name); //Name added to the memory variable
                    UI_Grocery_List_Names.Add(The_List); //Name added to the observable collection, which will automatically update the UI
                    Save_ShoppingList_Names_XML(UI_Grocery_List_Names); //Generate the XML file for the shopping list names
                }

                The_List.Main_ShoppingList_Tap_Command.Execute(null);
            }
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
                Update_Home();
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
                                                      && item.UI_Name != "Recipes").Select(item =>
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

                    //Older versions saved the "Recipes" header as if it was a recipe, so skip it
                    if (Name != null && Name != "Recipes" && !Recipe_List_Names.Any(item => item.UI_Name == Name))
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

        async void OnHelpClicked(object? sender, EventArgs e)
        {
            await HelpInfo.Show(this);
        }
    }
}
