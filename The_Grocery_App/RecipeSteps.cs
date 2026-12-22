using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace The_Grocery_App
{
    //Cortana: the full recipe (how to cook it) that comes back with a Smart List. Saved next to the recipe's grocery list.
    public class RecipeSteps
    {
        public string title { get; set; } = string.Empty;
        public string servings { get; set; } = string.Empty;
        public string time { get; set; } = string.Empty;
        public List<string> ingredients { get; set; } = new();
        public List<string> steps { get; set; } = new();
        public string tip { get; set; } = string.Empty;

        //"8 steps · 45 min · Serves 4"
        public string Summary
        {
            get
            {
                var Parts = new List<string> { $"{steps.Count} step{(steps.Count == 1 ? "" : "s")}" };
                if (!string.IsNullOrWhiteSpace(time))
                {
                    Parts.Add(time);
                }

                if (!string.IsNullOrWhiteSpace(servings))
                {
                    Parts.Add($"Serves {servings}");
                }

                return string.Join("  ·  ", Parts);
            }
        }

        static string File_Path(string? Recipe_List) =>
            Path.Combine(FileSystem.AppDataDirectory, $"{Recipe_List}_RecipeSteps.json");

        public static void Save(string? Recipe_List, RecipeSteps? The_Steps)
        {
            try
            {
                if (string.IsNullOrEmpty(Recipe_List))
                {
                    return;
                }

                if (The_Steps is null || The_Steps.steps.Count == 0)
                {
                    Delete(Recipe_List);
                    return;
                }

                File.WriteAllText(File_Path(Recipe_List), JsonSerializer.Serialize(The_Steps));
            }
            catch { }   //Losing the steps should never break the list
        }

        public static RecipeSteps? Load(string? Recipe_List)
        {
            try
            {
                if (string.IsNullOrEmpty(Recipe_List))
                {
                    return null;
                }

                string Path_ = File_Path(Recipe_List);
                if (!File.Exists(Path_))
                {
                    return null;
                }

                var The_Steps = JsonSerializer.Deserialize<RecipeSteps>(File.ReadAllText(Path_));
                return The_Steps is { steps.Count: > 0 } ? The_Steps : null;
            }
            catch { return null; }
        }

        public static void Delete(string? Recipe_List)
        {
            try
            {
                if (string.IsNullOrEmpty(Recipe_List))
                {
                    return;
                }

                if (File.Exists(File_Path(Recipe_List)))
                {
                    File.Delete(File_Path(Recipe_List));
                }
            }
            catch { }
        }
    }

    //One numbered step on the cooking page - tap it to tick it off while you cook
    public class Cooking_Step : INotifyPropertyChanged
    {
        public int Number { get; init; }
        public string Text { get; init; } = string.Empty;

        bool _Is_Done;
        public bool Is_Done
        {
            get => _Is_Done;
            set { if (_Is_Done != value) { _Is_Done = value; Changed(); Changed(nameof(Text_Decoration)); Changed(nameof(Row_Opacity)); } }
        }

        public TextDecorations Text_Decoration => Is_Done ? TextDecorations.Strikethrough : TextDecorations.None;
        public double Row_Opacity => Is_Done ? 0.45 : 1.0;

        public event PropertyChangedEventHandler? PropertyChanged;
        void Changed([CallerMemberName] string? Name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(Name));
    }
}
