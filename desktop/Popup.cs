using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace AgenticStudio {
    // Themed replacement for MessageBox.Show: same arguments and results, Agentic Studio colors.
    internal static class Popup {
        static SolidColorBrush B(string value){return new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));}
        static readonly Brush Bg=B("#242820"),Panel=B("#343A29"),Line=B("#8C754B"),Muted=B("#E0D4B7"),Ink=B("#FFF0D6"),Gold=B("#F1C277"),Raised=B("#484831");

        internal static MessageBoxResult Show(string text,string caption){return Show(null,text,caption,MessageBoxButton.OK,MessageBoxImage.None);}
        internal static MessageBoxResult Show(string text,string caption,MessageBoxButton buttons){return Show(null,text,caption,buttons,MessageBoxImage.None);}
        internal static MessageBoxResult Show(string text,string caption,MessageBoxButton buttons,MessageBoxImage image){return Show(null,text,caption,buttons,image);}
        internal static MessageBoxResult Show(Window owner,string text,string caption){return Show(owner,text,caption,MessageBoxButton.OK,MessageBoxImage.None);}
        internal static MessageBoxResult Show(Window owner,string text,string caption,MessageBoxButton buttons){return Show(owner,text,caption,buttons,MessageBoxImage.None);}

        internal static MessageBoxResult Show(Window owner,string text,string caption,MessageBoxButton buttons,MessageBoxImage image) {
            try { return ShowThemed(owner,text,caption,buttons,image); }
            catch { return owner!=null?MessageBox.Show(owner,text,caption,buttons,image):MessageBox.Show(text,caption,buttons,image); }
        }

        static MessageBoxResult ShowThemed(Window owner,string text,string caption,MessageBoxButton buttons,MessageBoxImage image) {
            if(owner==null&&Application.Current!=null)
                owner=Application.Current.Windows.OfType<Window>().FirstOrDefault(w=>w.IsActive&&w.IsVisible)??(Application.Current.MainWindow!=null&&Application.Current.MainWindow.IsVisible?Application.Current.MainWindow:null);
            MessageBoxResult cancelResult=buttons==MessageBoxButton.YesNo?MessageBoxResult.No:buttons==MessageBoxButton.OK?MessageBoxResult.OK:MessageBoxResult.Cancel;
            var result=cancelResult;
            var window=new Window{Title=caption,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,SizeToContent=SizeToContent.WidthAndHeight,
                ShowInTaskbar=owner==null,Background=Bg,Foreground=Ink,MinWidth=380,MaxWidth=560,FontSize=13,
                WindowStartupLocation=owner!=null?WindowStartupLocation.CenterOwner:WindowStartupLocation.CenterScreen};
            if(owner!=null&&owner.IsLoaded)window.Owner=owner;

            var frame=new Border{BorderBrush=Line,BorderThickness=new Thickness(1),Background=Panel};
            var layout=new DockPanel();frame.Child=layout;window.Content=frame;

            // Title bar (drag to move, × closes like Cancel/No).
            var bar=new DockPanel{Background=Bg,LastChildFill=true};
            var close=new Button{Content="×",Width=40,Height=34,Foreground=Muted,Background=Brushes.Transparent,BorderThickness=new Thickness(0),FontSize=16,Cursor=Cursors.Hand,Focusable=false};
            close.Template=Template(0);close.Click+=delegate{result=cancelResult;window.Close();};
            DockPanel.SetDock(close,Dock.Right);bar.Children.Add(close);
            bar.Children.Add(new TextBlock{Text=caption,Foreground=Gold,FontSize=13,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(16,0,8,0),TextTrimming=TextTrimming.CharacterEllipsis});
            bar.MouseLeftButtonDown+=delegate{try{window.DragMove();}catch{}};
            DockPanel.SetDock(bar,Dock.Top);layout.Children.Add(bar);

            // Buttons.
            var row=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(22,4,22,20)};
            Action<string,MessageBoxResult,bool> add=delegate(string label,MessageBoxResult value,bool primary){
                var b=new Button{Content=label,MinWidth=92,Padding=new Thickness(16,9,16,9),Margin=new Thickness(8,0,0,0),Cursor=Cursors.Hand,FontSize=13,
                    Foreground=primary?Bg:Ink,Background=primary?Gold:Raised,BorderBrush=primary?Gold:Line,BorderThickness=new Thickness(1),
                    FontWeight=primary?FontWeights.SemiBold:FontWeights.Normal,IsDefault=primary,IsCancel=value==cancelResult};
                b.Template=Template(5);
                b.MouseEnter+=delegate{b.Opacity=.85;};b.MouseLeave+=delegate{b.Opacity=1;};
                b.Click+=delegate{result=value;window.Close();};
                row.Children.Add(b);
                if(primary)window.Loaded+=delegate{b.Focus();};
            };
            if(buttons==MessageBoxButton.YesNo||buttons==MessageBoxButton.YesNoCancel){
                add("Yes",MessageBoxResult.Yes,true);add("No",MessageBoxResult.No,false);
                if(buttons==MessageBoxButton.YesNoCancel)add("Cancel",MessageBoxResult.Cancel,false);
            } else {
                add("OK",MessageBoxResult.OK,true);
                if(buttons==MessageBoxButton.OKCancel)add("Cancel",MessageBoxResult.Cancel,false);
            }
            DockPanel.SetDock(row,Dock.Bottom);layout.Children.Add(row);

            // Icon + message.
            var content=new DockPanel{Margin=new Thickness(22,20,22,18)};
            string glyph=null;Brush tint=Gold;
            if(image==MessageBoxImage.Question){glyph="?";}
            else if(image==MessageBoxImage.Warning){glyph="!";tint=B("#E8B848");}
            else if(image==MessageBoxImage.Error){glyph="✕";tint=B("#E6605A");}
            else if(image==MessageBoxImage.Information){glyph="i";tint=B("#62C478");}
            if(glyph!=null){
                var badge=new Border{Width=34,Height=34,CornerRadius=new CornerRadius(17),BorderBrush=tint,BorderThickness=new Thickness(2),Margin=new Thickness(0,0,16,0),VerticalAlignment=VerticalAlignment.Top,
                    Child=new TextBlock{Text=glyph,Foreground=tint,FontSize=17,FontWeight=FontWeights.Bold,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center}};
                DockPanel.SetDock(badge,Dock.Left);content.Children.Add(badge);
            }
            content.Children.Add(new TextBlock{Text=text??"",Foreground=Ink,FontSize=14,TextWrapping=TextWrapping.Wrap,LineHeight=21,VerticalAlignment=VerticalAlignment.Center});
            layout.Children.Add(content);

            window.KeyDown+=delegate(object sender,KeyEventArgs e){
                if(e.Key==Key.C&&Keyboard.Modifiers==ModifierKeys.Control){try{Clipboard.SetText(caption+"\n\n"+text);}catch{}e.Handled=true;}
            };
            window.ShowDialog();
            return result;
        }

        static ControlTemplate Template(double radius) {
            var template=new ControlTemplate(typeof(Button));
            var border=new FrameworkElementFactory(typeof(Border)){Name="Frame"};
            border.SetValue(Border.CornerRadiusProperty,new CornerRadius(radius));
            border.SetValue(Border.SnapsToDevicePixelsProperty,true);
            border.SetBinding(Border.BackgroundProperty,new System.Windows.Data.Binding("Background"){RelativeSource=System.Windows.Data.RelativeSource.TemplatedParent});
            border.SetBinding(Border.BorderBrushProperty,new System.Windows.Data.Binding("BorderBrush"){RelativeSource=System.Windows.Data.RelativeSource.TemplatedParent});
            border.SetBinding(Border.BorderThicknessProperty,new System.Windows.Data.Binding("BorderThickness"){RelativeSource=System.Windows.Data.RelativeSource.TemplatedParent});
            var presenter=new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty,HorizontalAlignment.Center);
            presenter.SetValue(ContentPresenter.VerticalAlignmentProperty,VerticalAlignment.Center);
            presenter.SetBinding(ContentPresenter.MarginProperty,new System.Windows.Data.Binding("Padding"){RelativeSource=System.Windows.Data.RelativeSource.TemplatedParent});
            border.AppendChild(presenter);
            template.VisualTree=border;
            var focus=new Trigger{Property=UIElement.IsKeyboardFocusedProperty,Value=true};
            focus.Setters.Add(new Setter(Border.BorderBrushProperty,Ink,"Frame"));
            template.Triggers.Add(focus);
            return template;
        }
    }
}
