using VolumeControlApp.ViewModels;
namespace VolumeControlApp.Controls;

public sealed class SmartProfilesPanel : ContentView
{
    public SmartProfilesPanel()
    {
        var root = new VerticalStackLayout { Spacing = 9, Padding = new Thickness(0, 2) };
        root.Add(new Label { Text = "Tự động chuyển profile", FontSize = 14, FontAttributes = FontAttributes.Bold });
        var automatic = new Switch(); automatic.SetBinding(Switch.IsToggledProperty, nameof(MainViewModel.SmartProfilesEnabled));
        root.Add(SwitchRow("Tự chuyển theo ứng dụng / giờ", automatic));
        var status = new Label { FontSize = 12 }; status.SetBinding(Label.TextProperty, nameof(MainViewModel.SmartProfileStatus)); root.Add(status);
        root.Add(new Label { Text = "Chọn thủ công tạm dừng 30 phút. Quy tắc đầu tiên khớp được ưu tiên; chờ ổn định 3 giây.", FontSize = 11 });
        var resume = new Button { Text = "Tiếp tục tự chuyển", FontSize = 12 }; resume.SetBinding(Button.CommandProperty, nameof(MainViewModel.ResumeSmartProfilesCommand)); resume.HorizontalOptions = LayoutOptions.Start; root.Add(resume);
        var rules = new Picker { Title = "Quy tắc hiện có" }; rules.SetBinding(Picker.ItemsSourceProperty, nameof(MainViewModel.SmartRules)); rules.SetBinding(Picker.SelectedItemProperty, nameof(MainViewModel.SelectedSmartRule)); root.Add(rules);
        var delete = new Button { Text = "Xóa quy tắc đã chọn", FontSize = 12 }; delete.SetBinding(Button.CommandProperty, nameof(MainViewModel.DeleteSmartRuleCommand)); delete.HorizontalOptions = LayoutOptions.Start; root.Add(delete);
        var name = new Entry { Placeholder = "Tên quy tắc" }; name.SetBinding(Entry.TextProperty, nameof(MainViewModel.RuleName)); root.Add(name);
        var process = new Entry { Placeholder = "Process: game.exe, spotify (trống = theo giờ)" }; process.SetBinding(Entry.TextProperty, nameof(MainViewModel.RuleProcesses)); root.Add(process);
        var profiles = new Picker { Title = "Profile đích", ItemDisplayBinding = new Binding("Name") }; profiles.SetBinding(Picker.ItemsSourceProperty, nameof(MainViewModel.Profiles)); profiles.SetBinding(Picker.SelectedItemProperty, nameof(MainViewModel.RuleTargetProfile)); root.Add(profiles);
        var start = new Picker { Title = "Từ giờ", WidthRequest = 100 }; start.SetBinding(Picker.ItemsSourceProperty, nameof(MainViewModel.RuleHours)); start.SetBinding(Picker.SelectedItemProperty, nameof(MainViewModel.RuleStartHour));
        var end = new Picker { Title = "Đến giờ", WidthRequest = 100 }; end.SetBinding(Picker.ItemsSourceProperty, nameof(MainViewModel.RuleHours)); end.SetBinding(Picker.SelectedItemProperty, nameof(MainViewModel.RuleEndHour));
        root.Add(new FlexLayout { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap, Children = { start, end, new Label { Text = "Giờ bằng nhau = cả ngày", FontSize = 11, VerticalOptions = LayoutOptions.Center } } });
        var foreground = new Switch(); foreground.SetBinding(Switch.IsToggledProperty, nameof(MainViewModel.RuleForegroundOnly));
        root.Add(SwitchRow("Chỉ ứng dụng đang ở phía trước", foreground));
        var add = new Button { Text = "Thêm quy tắc", FontSize = 12 }; add.SetBinding(Button.CommandProperty, nameof(MainViewModel.AddSmartRuleCommand)); add.HorizontalOptions = LayoutOptions.Start; root.Add(add);
        foreach (var label in root.Children.OfType<Label>()) label.SetDynamicResource(Label.TextColorProperty, label.FontAttributes == FontAttributes.Bold ? "StudioText" : "StudioMuted");
        add.SetDynamicResource(Button.BackgroundColorProperty, "StudioAccent");
        add.SetDynamicResource(Button.TextColorProperty, "StudioAccentText");
        Content = root;
    }

    private static Grid SwitchRow(string text, Switch toggle)
    {
        var label = new Label { Text = text, FontSize = 13, VerticalOptions = LayoutOptions.Center };
        label.SetDynamicResource(Label.TextColorProperty, "StudioText");
        var row = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
        row.Add(label);
        row.Add(toggle, 1);
        return row;
    }
}
