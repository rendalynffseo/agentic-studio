using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace AgenticStudio {
    internal sealed class HomepageModelPicker : StackPanel {
        const string Custom = ":custom";
        static readonly Regex ModelId = new Regex(@"^[a-z0-9][a-z0-9._:/-]{0,99}$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        readonly ComboBox models = new ComboBox { MinWidth=170 };
        readonly ComboBox providers = new ComboBox { MinWidth=170 };
        readonly TextBox custom = new TextBox { MaxLength=100, Padding=new Thickness(6), Margin=new Thickness(0,6,0,0) };
        readonly PasswordBox key = new PasswordBox { MaxLength=512, Padding=new Thickness(6) };
        readonly StackPanel credentials = new StackPanel();
        readonly TextBlock keyHint = new TextBlock { TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,4,0,0) };
        readonly string settingsFile = Path.Combine(Data.Root,"desktop","homepage-draft-settings.json");
        readonly Dictionary<string,string> savedModels = new Dictionary<string,string>();
        internal string Provider { get { return (string)((ComboBoxItem)providers.SelectedItem).Tag; } }
        internal string ApiKey { get { return Provider=="codex"?"":key.Password.Trim(); } }

        internal HomepageModelPicker(Func<string,Action,Button> makeButton,Brush text,Action<string> feedback) {
            var providerLabel=new Label { Content="AI provider", Target=providers, Foreground=text };
            AutomationProperties.SetLabeledBy(providers,providerLabel);
            Children.Add(providerLabel);
            Children.Add(providers);
            AddChoice(providers,"OpenAI Codex","codex");
            AddChoice(providers,"DeepSeek","deepseek");
            AddChoice(providers,"Google Gemini","gemini");
            var label=new Label { Content="AI model for homepage content", Target=models, Foreground=text };
            AutomationProperties.SetLabeledBy(models,label);
            AutomationProperties.SetName(custom,"Custom model ID");
            custom.ToolTip="Enter a model ID supported by the selected provider.";
            Children.Add(label);
            var row=new DockPanel();
            var save=makeButton("Save AI settings",delegate {
                string model=Save();
                feedback(model==""?"Saved Codex default.":"Saved model "+model+".");
            });
            save.Margin=new Thickness(8,0,0,0);
            DockPanel.SetDock(save,Dock.Right);
            row.Children.Add(save);
            row.Children.Add(models);
            Children.Add(row);
            Children.Add(custom);
            var keyLabel=new Label { Content="Provider API key", Target=key, Foreground=text };
            AutomationProperties.SetLabeledBy(key,keyLabel);
            credentials.Children.Add(keyLabel);
            credentials.Children.Add(key);
            credentials.Children.Add(keyHint);
            Children.Add(credentials);

            var settings=ReadSettings();
            savedModels["codex"]=Data.Get(settings,"codex_model");
            savedModels["deepseek"]=Data.Get(settings,"deepseek_model");
            savedModels["gemini"]=Data.Get(settings,"gemini_model");
            if(savedModels["codex"]=="") savedModels["codex"]=Data.Get(settings,"model");
            models.SelectionChanged+=delegate {
                var selected=models.SelectedItem as ComboBoxItem;
                custom.Visibility=selected!=null&&(string)selected.Tag==Custom?Visibility.Visible:Visibility.Collapsed;
            };
            providers.SelectionChanged+=delegate { ShowModels(); };
            string saved=Data.Get(settings,"provider");
            providers.SelectedIndex=saved=="deepseek"?1:saved=="gemini"?2:0;
        }

        void ShowModels() {
            string provider=Provider;
            key.Clear();
            credentials.Visibility=provider=="codex"?Visibility.Collapsed:Visibility.Visible;
            keyHint.Text=provider=="gemini"
                ?"Enter a Google AI Studio API key. Google receives the homepage text when you generate. The key is used for this dialog only."
                :"Enter a DeepSeek API key. DeepSeek receives the homepage text when you generate. The key is used for this dialog only.";
            models.Items.Clear();
            var choices=new Dictionary<string,ComboBoxItem>(StringComparer.OrdinalIgnoreCase);
            if(provider=="codex") {
                choices.Add("",AddChoice(models,"Codex default",""));
                foreach(var model in CachedModels()) {
                    string slug=Data.Get(model,"slug");
                    if (!ModelId.IsMatch(slug)||choices.ContainsKey(slug)||Data.Get(model,"visibility")!="list") continue;
                    string name=Data.Get(model,"display_name");
                    choices.Add(slug,AddChoice(models,name==""?slug:name,slug));
                }
            } else if(provider=="deepseek") {
                choices.Add("deepseek-flash",AddChoice(models,"DeepSeek Flash","deepseek-flash"));
                choices.Add("deepseek-v4-pro",AddChoice(models,"DeepSeek V4 Pro","deepseek-v4-pro"));
            } else {
                choices.Add("gemini-3.8-flash",AddChoice(models,"Gemini 3.8 Flash","gemini-3.8-flash"));
                choices.Add("gemini-3.5-flash-lite",AddChoice(models,"Gemini 3.5 Flash-Lite","gemini-3.5-flash-lite"));
            }
            var customChoice=AddChoice(models,"Enter a model ID…",Custom);
            string saved=savedModels[provider];
            custom.Clear();
            ComboBoxItem selected;
            if(choices.TryGetValue(saved,out selected)) models.SelectedItem=selected;
            else if(ModelId.IsMatch(saved)) { custom.Text=saved;models.SelectedItem=customChoice; }
            else models.SelectedIndex=0;
        }

        static ComboBoxItem AddChoice(ComboBox choices,string label,string value) {
            var item=new ComboBoxItem { Content=label, Tag=value };
            choices.Items.Add(item);
            return item;
        }

        static List<Dictionary<string,object>> CachedModels() {
            try {
                string folder=Environment.GetEnvironmentVariable("CODEX_HOME");
                if(String.IsNullOrWhiteSpace(folder))
                    folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex");
                var cache=new FileInfo(Path.Combine(folder,"models_cache.json"));
                if(cache.Exists&&cache.Length<=2*1024*1024) return Data.Rows(Data.Read(cache.FullName),"models");
            } catch (IOException) {
            } catch (UnauthorizedAccessException) {
            } catch (ArgumentException) {
            } catch (InvalidOperationException) {
            } catch (KeyNotFoundException) {
            } catch (InvalidCastException) { }
            return new List<Dictionary<string,object>>();
        }

        Dictionary<string,object> ReadSettings() {
            try {
                if(File.Exists(settingsFile))return Data.Read(settingsFile)??new Dictionary<string,object>();
            } catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            return new Dictionary<string,object>();
        }

        internal string Save() {
            string model=(string)((ComboBoxItem)models.SelectedItem).Tag;
            if(model==Custom) {
                model=custom.Text.Trim();
                if(!ModelId.IsMatch(model)) throw new InvalidOperationException("Enter a valid model ID or choose a listed model.");
            }
            savedModels[Provider]=model;
            var settings=new Dictionary<string,object> {{"provider",Provider}};
            foreach(var choice in savedModels)settings.Add(choice.Key+"_model",choice.Value);
            Data.Save(settingsFile,settings);
            return model;
        }
    }
}
