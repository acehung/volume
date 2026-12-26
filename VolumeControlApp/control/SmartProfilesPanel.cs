using VolumeControlApp.ViewModels;
namespace VolumeControlApp.Controls;

public sealed class SmartProfilesPanel : ContentView
{
    public SmartProfilesPanel()
    {
        var root = new VerticalStackLayout { Spacing = 9, Padding = new Thickness(0, 12) };
        root.Add(new Label { Text = "SMART PROFILES", FontSize = 12, FontAttributes = FontAttributes.Bold });
        var automatic = new Switch(); automatic.SetBinding(Switch.IsToggledProperty, nameof(MainViewModel.SmartProfilesEnabled));
        root.Add(new HorizontalStackLayout { Spacing = 12, Children = { new Label { Text = "Tự chuyển theo ứng dụng / giờ", VerticalOptions = LayoutOptions.Center }, automatic } });
        var status = new Label { FontSize = 12 }; status.SetBinding(Label.TextProperty, nameof(MainViewModel.SmartProfileStatus)); root.Add(status);
        root.Add(new Label { Text = "Chọn thủ công tạm dừng 30 phút. Rule đầu tiên khớp được ưu tiên; chờ ổn định 3 giây.", FontSize = 11 });
        var resume = new Button { Text = "Tiếp tục tự chuyển", FontSize = 12 }; resume.SetBinding(Button.CommandProperty, nameof(MainViewModel.ResumeSmartProfilesCommand)); root.Add(resume);
        var rules = new Picker { Title = "Rules hiện tại / chọn để xóa" }; rules.SetBinding(Picker.ItemsSourceProperty, nameof(MainViewModel.SmartRules)); rules.SetBinding(Picker.SelectedItemProperty, nameof(MainViewModel.SelectedSmartRule)); root.Add(rules);
        var delete = new Button { Text = "Xóa rule đã chọn", FontSize = 12 }; delete.SetBinding(Button.CommandProperty, nameof(MainViewModel.DeleteSmartRuleCommand)); root.Add(delete);
        var name = new Entry { Placeholder = "Tên rule" }; name.SetBinding(Entry.TextProperty, nameof(MainViewModel.RuleName)); root.Add(name);
        var process = new Entry { Placeholder = "Process: game.exe, spotify (trống = theo giờ)" }; process.SetBinding(Entry.TextProperty, nameof(MainViewModel.RuleProcesses)); root.Add(process);
        var profiles = new Picker { Title = "Profile đích", ItemDisplayBinding = new Binding("Name") }; profiles.SetBinding(Picker.ItemsSourceProperty, nameof(MainViewModel.Profiles)); profiles.SetBinding(Picker.SelectedItemProperty, nameof(MainViewModel.RuleTargetProfile)); root.Add(profiles);
        var start = new Picker { Title = "Từ giờ", WidthRequest = 100 }; start.SetBinding(Picker.ItemsSourceProperty, nameof(MainViewModel.RuleHours)); start.SetBinding(Picker.SelectedItemProperty, nameof(MainViewModel.RuleStartHour));
        var end = new Picker { Title = "Đến giờ", WidthRequest = 100 }; end.SetBinding(Picker.ItemsSourceProperty, nameof(MainViewModel.RuleHours)); end.SetBinding(Picker.SelectedItemProperty, nameof(MainViewModel.RuleEndHour));
        root.Add(new FlexLayout { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap, Children = { start, end, new Label { Text = "Giờ bằng nhau = cả ngày", FontSize = 11, VerticalOptions = LayoutOptions.Center } } });
        var foreground = new Switch(); foreground.SetBinding(Switch.IsToggledProperty, nameof(MainViewModel.RuleForegroundOnly));
        root.Add(new HorizontalStackLayout { Spacing = 12, Children = { new Label { Text = "Chỉ ứng dụng đang ở phía trước", VerticalOptions = LayoutOptions.Center }, foreground } });
        var add = new Button { Text = "Thêm rule", FontSize = 12 }; add.SetBinding(Button.CommandProperty, nameof(MainViewModel.AddSmartRuleCommand)); root.Add(add);
        Content = root;
    }
}
