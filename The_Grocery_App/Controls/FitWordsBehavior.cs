namespace The_Grocery_App.Controls
{
    //Cortana: keeps long item names readable next to the Quantity / Size / Quality chips.
    //Lines may still wrap BETWEEN words ("Canned" / "Mushrooms"), but a single word never gets chopped ("Mushroom" / "s").
    //If the longest word doesn't fit the name column, the font shrinks just enough for it to fit (never below Min_Font_Size).
    public class FitWordsBehavior : Behavior<Label>
    {
        public double Max_Font_Size { get; set; } = 16;
        public double Min_Font_Size { get; set; } = 11;

        Label? _Label;

        protected override void OnAttachedTo(Label The_Label)
        {
            base.OnAttachedTo(The_Label);
            _Label = The_Label;
            The_Label.SizeChanged += On_Changed;
            The_Label.PropertyChanged += On_Property_Changed;
            Fit();
        }

        protected override void OnDetachingFrom(Label The_Label)
        {
            The_Label.SizeChanged -= On_Changed;
            The_Label.PropertyChanged -= On_Property_Changed;
            _Label = null;
            base.OnDetachingFrom(The_Label);
        }

        void On_Changed(object? sender, EventArgs e) => Fit();

        void On_Property_Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            //Rows get recycled while scrolling, so re-fit whenever the name changes
            if (e.PropertyName == Label.TextProperty.PropertyName)
            {
                Fit();
            }
        }

        void Fit()
        {
            if (_Label is null)
            {
                return;
            }

            double Available = _Label.Width - 4;   //A little breathing room
            string Text = _Label.Text ?? "";

            if (Available <= 0 || Text.Length == 0)
            {
                if (_Label.FontSize != Max_Font_Size)
                {
                    _Label.FontSize = Max_Font_Size;
                }

                return;
            }

            //Widest single word at the normal size
            double Widest = 0;
            foreach (var Word in Text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                Widest = Math.Max(Widest, Word_Width(Word, Max_Font_Size));
            }

            double Size = Widest <= Available
                ? Max_Font_Size
                : Math.Max(Min_Font_Size, Math.Floor(Max_Font_Size * Available / Widest * 2) / 2);   //Round down to the nearest 0.5

            if (Math.Abs(_Label.FontSize - Size) > 0.01)
            {
                _Label.FontSize = Size;
            }
        }

        //Nunito Bold glyph widths (per 1000 units) for printable ASCII, measured from the bundled font file
        static readonly int[] Nunito_Bold_Widths =
        {
            271, 248, 448, 600, 600, 945, 726, 243, 358, 358, 453, 600, 248, 434, 248, 313,
            600, 600, 600, 600, 600, 600, 600, 600, 600, 600, 248, 248, 600, 600, 600, 459,
            950, 744, 688, 680, 762, 597, 562, 736, 773, 282, 354, 665, 562, 868, 748, 785,
            652, 785, 686, 631, 621, 738, 713, 1113, 672, 618, 605, 354, 313, 354, 600, 500,
            377, 547, 600, 472, 600, 542, 364, 604, 585, 255, 259, 536, 319, 877, 585, 576,
            600, 600, 392, 488, 384, 579, 527, 853, 546, 526, 474, 391, 288, 391, 600,
        };

        static double Word_Width(string Word, double Font_Size)
        {
            double Units = 0;
            foreach (char C in Word)
            {
                Units += (C >= 32 && C <= 126) ? Nunito_Bold_Widths[C - 32] : 620;   //Accents etc: assume a wide-ish letter
            }
            return Units / 1000.0 * Font_Size;
        }
    }
}
