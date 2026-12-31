using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace M15Control
{
    /// <summary>The popup where the laptop is picked, with what the app can control on each one.</summary>
    public class ModelPanel
    {
        readonly Popup _popup;
        readonly Panel _body;
        readonly Model _real, _chosen;
        readonly int _keyboard;             // the one that is connected, 0 = none
        readonly Action<string> _choose;    // null = the detected one
        readonly Func<bool> _trying;
        readonly Action _try;
        StackPanel _facts;

        public ModelPanel(Popup popup, Panel body, Model real, Model chosen, int keyboard, Action<string> choose, Func<bool> trying, Action try_)
        {
            _popup = popup; _body = body; _real = real; _chosen = chosen; _keyboard = keyboard; _choose = choose; _trying = trying; _try = try_;
        }

        /// <summary>Model names go in capitals, the way they look best in the window.</summary>
        public static string Name(Model m) { return m == Models.Unknown ? m.Name : m.Name.ToUpperInvariant(); }

        public static string State(Model real, Model chosen)
        {
            return Models.Preview(real, chosen) ? "Preview Only" : chosen == Models.Unknown ? "Readings Only" : chosen == real ? "Detected" : "Picked by Hand";
        }

        public void Open() { Draw_(); _popup.IsOpen = true; }

        public void Draw_()
        {
            _body.Children.Clear();
            Add(new TextBlock { Text = Ui.T("This Computer: " + Name(_real)), FontSize = 17, FontWeight = FontWeights.SemiBold });
            Add(Gray("Officially verified only on the M15 R7.", 6));

            Pick("Alienware", Models.All.Where(x => x.Lights && !x.Dell)); Pick("Dell G Series", Models.All.Where(x => x.Lights && x.Dell));
            _facts = new StackPanel { Margin = new Thickness(0, 16, 0, 0), MinHeight = 130 }; Add(_facts);
            Facts(_chosen);
        }

        void Pick(string family, IEnumerable<Model> models)
        {
            Add(Gray(family, 12));
            var grid = new UniformGrid { Columns = 5 };
            foreach (Model m in models)
            {
                Model at = m;
                var r = new RadioButton { Content = Ui.T(Name(m)), GroupName = "model", IsChecked = m == _chosen, FontSize = 12 };
                r.SetResourceReference(FrameworkElement.StyleProperty, "Seg");
                r.Click += (s, e) => Facts(at);
                grid.Children.Add(r);
            }
            var rail = new Border { Child = grid, Margin = new Thickness(0, 6, 0, 0) }; rail.SetResourceReference(FrameworkElement.StyleProperty, "Rail");
            Add(rail);
        }

        void Facts(Model m)
        {
            _facts.Children.Clear();
            Fact("Fans", m == Models.Unknown ? "Readings only" : "Curves and Dell modes");
            string keys = m.KeyText;
            if (m == _real && _keyboard != 0) keys = Boards.Of(_keyboard) != Board.None ? "One light for each key" : _trying() ? "One light for each key, trying it out" : "One light for each key, not turned on yet";
            Fact("Keyboard", keys); Fact("Rear Lights", m.RearText);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
            if (m != _chosen)
            {
                bool preview = Models.Preview(_real, m);
                _facts.Children.Add(Gray(m == _real ? "This is the detected model." : preview ? "This computer was detected as " + Name(_real) + ", so this would only be a preview: the window looks like the other model and no light is changed."
                    : "Use it only if this really is your laptop. The fans always follow the computer that was detected.", 8));
                buttons.Children.Add(Flat("Use " + Name(m), () => _choose(m == _real ? null : m.Id)));
            }
            else if (_chosen != _real) buttons.Children.Add(Flat("Back to " + Name(_real), () => _choose(null)));
            if (_keyboard != 0 && Boards.Of(_keyboard) == Board.None && !_trying()) buttons.Children.Add(Flat("Try the Keyboard Lights", _try));
            if (buttons.Children.Count > 0) _facts.Children.Add(buttons);
        }

        void Fact(string name, string value)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 7) };
            row.Children.Add(new TextBlock { Text = Ui.T(name), Width = 100, Foreground = Draw.B(0x9A9FA9) });
            row.Children.Add(new TextBlock { Text = Ui.T(value), TextWrapping = TextWrapping.Wrap });
            _facts.Children.Add(row);
        }

        void Add(UIElement e) { _body.Children.Add(e); }
        static TextBlock Gray(string s, double top) { return new TextBlock { Text = Ui.T(s), TextWrapping = TextWrapping.Wrap, Foreground = Draw.B(0x9A9FA9), Margin = new Thickness(0, top, 0, 0) }; }
        static Button Flat(string text, Action click) { var b = new Button { Content = Ui.T(text), Margin = new Thickness(0, 0, 8, 0) }; b.SetResourceReference(FrameworkElement.StyleProperty, "Flat"); b.Click += (s, e) => click(); return b; }
    }
}
