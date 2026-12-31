using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Pcl.Windows.Core;

namespace Pcl.Windows.App;

internal static class Program
{
    [STAThread]
    public static void Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        app.Run(new LauncherWindow());
    }
}

internal sealed class LauncherWindow : Window
{
    private readonly LauncherStore store = new();
    private readonly LauncherSettings settings;
    private readonly HttpClient http = new() { Timeout = TimeSpan.FromMinutes(5) };
    private readonly MinecraftService minecraft;
    private readonly ModService mods;
    private readonly InstallerLoaders loaders;
    private readonly ModUpdates updates;
    private readonly JavaRuntimes runtimes;
    private readonly PlayerProfileService profiles;
    private readonly CurseForgeService curse;
    private readonly YggdrasilService ygg;
    private readonly MicrosoftLogin login;
    private Player? microsoftPlayer;
    private DateTime microsoftAuthenticatedAt;
    private readonly StackPanel content = new() { Margin = new Thickness(24) };
    private readonly TextBlock status = new() { Text = "就绪", Margin = new Thickness(12, 7, 12, 7), TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel nav = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly StackPanel launchSidebar = new() { Width = 285, Background = Brushes.White, Margin = new Thickness(0) };
    private readonly Dictionary<string, Button> tabs = new();
    private readonly CancellationTokenSource lifetime = new();
    private CancellationTokenSource? operation;
    private string page = "启动";
    private readonly string tokenPath;
    private IReadOnlyList<GameVersion> versions = Array.Empty<GameVersion>();
    private static readonly ControlTemplate TabTemplate = (ControlTemplate)System.Windows.Markup.XamlReader.Parse("""
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                         xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="Button">
          <Border x:Name="pill" Background="{TemplateBinding Background}" CornerRadius="14">
            <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsMouseOver" Value="True">
              <Setter TargetName="pill" Property="Opacity" Value="0.8"/>
            </Trigger>
            <Trigger Property="IsPressed" Value="True">
              <Setter TargetName="pill" Property="Opacity" Value="0.6"/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
        """);
    private static SolidColorBrush Brush(string color) => (SolidColorBrush)new BrushConverter().ConvertFromString(color)!;

    public LauncherWindow()
    {
        settings = store.Load();
        tokenPath = Path.Combine(store.DataDirectory, "account.dat");
        http.DefaultRequestHeaders.UserAgent.ParseAdd("PCL-Windows-Community/0.1");
        var downloads = new Downloads(http);
        minecraft = new(downloads);
        mods = new(downloads);
        loaders = new(downloads, minecraft);
        updates = new(downloads, mods);
        runtimes = new(downloads);
        profiles = new(http);
        curse = new(http);
        ygg = new(http, downloads);
        login = new(http);
        Title = "Plain Craft Launcher (PCL) Windows 社区移植版";
        Width = 1080; Height = 690; MinWidth = 780; MinHeight = 500;
        Background = Brush("#F6FAFF");
        var dock = new DockPanel();
        var title = new Grid { Height = 48, Background = Brush("#1370F3") };
        title.Children.Add(new TextBlock { Text = "PCL  WIN", Foreground = Brushes.White, FontSize = 20,
            FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 0, 0) });
        title.Children.Add(nav);
        DockPanel.SetDock(title, Dock.Top); dock.Children.Add(title);
        var bottom = new DockPanel { Background = Brush("#DDEBFA") };
        var cancel = new Button { Content = "取消任务", Margin = new Thickness(4), Padding = new Thickness(10, 3, 10, 3) };
        cancel.Click += (_, _) => operation?.Cancel();
        DockPanel.SetDock(cancel, Dock.Right);
        bottom.Children.Add(cancel); bottom.Children.Add(status);
        DockPanel.SetDock(bottom, Dock.Bottom); dock.Children.Add(bottom);
        DockPanel.SetDock(launchSidebar, Dock.Left); dock.Children.Add(launchSidebar);
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = content };
        dock.Children.Add(scroll); Content = dock;
        Closed += (_, _) => { lifetime.Cancel(); operation?.Cancel(); http.Dispose(); };
        ShowPage("启动");
        Loaded += async (_, _) => await CheckUpdates(false);
    }

    private async Task CheckUpdates(bool manual)
    {
        try
        {
            var updater = new LauncherUpdates(http);
            var current = typeof(Program).Assembly.GetName().Version ?? new Version(0, 2, 0);
            var release = await updater.CheckAsync(current, lifetime.Token);
            if (release is null)
            {
                if (manual) MessageBox.Show(this, "当前已是最新版本。", "检查更新");
                return;
            }
            if (MessageBox.Show(this, $"发现 {release.Tag}。下载并安装后启动器将重新启动。\n\n{release.Notes}",
                "启动器更新", MessageBoxButton.YesNo, MessageBoxImage.Information) != MessageBoxResult.Yes) return;
            Run(async ct =>
            {
                string stage = await updater.StageAsync(release, Path.Combine(store.DataDirectory, "Updates"), ct);
                UpdateInstaller.Start(stage);
                Application.Current.Shutdown();
            });
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { if (manual) Error(e); }
    }

    private void ShowPage(string destination)
    {
        page = destination;
        nav.Children.Clear(); tabs.Clear(); content.Children.Clear(); launchSidebar.Children.Clear();
        launchSidebar.Visibility = page == "启动" ? Visibility.Visible : Visibility.Collapsed;
        foreach (string item in new[] { "启动", "下载", "联机", "设置", "更多" })
        {
            bool selected = item == page || item == "下载" && page == "资源" || item == "更多" && page is "关于" or "任务";
            var button = new Button { Content = item, Template = TabTemplate, Width = 78, Height = 28,
                Margin = new Thickness(4, 0, 4, 0), Foreground = selected ? Brush("#0B5BCB") : Brushes.White,
                Background = selected ? Brushes.White : Brush("#1370F3"), BorderThickness = new Thickness(0) };
            button.Click += (_, _) => ShowPage(item == "更多" ? "关于" : item);
            nav.Children.Add(button); tabs[item] = button;
        }
        if (page != "启动") Heading(page);
        switch (page)
        {
            case "启动": LaunchPage(); break;
            case "下载":
                Button("资源下载", () => ShowPage("资源"));
                DownloadPage(); break;
            case "资源": ResourcePage(); break;
            case "联机": MultiplayerPage(); break;
            case "设置": SettingsPage(); break;
            case "任务":
                Text("当前任务会显示在窗口底部。可使用取消任务按钮停止下载。");
                Text("日志目录：" + Path.Combine(store.DataDirectory, "Logs"));
                Button("打开日志目录", () => OpenDirectory(Path.Combine(store.DataDirectory, "Logs")));
                break;
            case "关于": AboutPage(); Button("检查启动器更新", () => _ = CheckUpdates(true)); Button("任务列表", () => ShowPage("任务")); break;
        }
    }

    private void Heading(string text) => content.Children.Add(new TextBlock { Text = text, FontSize = 28,
        FontWeight = FontWeights.SemiBold, Foreground = Brush("#155A9F"), Margin = new Thickness(0, 0, 0, 14) });
    private void Text(string text) => content.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 5, 0, 7), FontSize = 14 });
    private void Button(string label, Action action)
    {
        var b = new Button { Content = label, Padding = new Thickness(12, 7, 12, 7),
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 5, 8, 5),
            Background = Brush("#D4E9FF"), BorderBrush = Brush("#93C4F5") };
        b.Click += (_, _) => Guard(action);
        content.Children.Add(b);
    }
    private TextBox Field(string label, string initial = "")
    {
        Text(label);
        var field = new TextBox { Text = initial, Padding = new Thickness(6), Margin = new Thickness(0, 0, 0, 5) };
        content.Children.Add(field); return field;
    }
    private ComboBox Combo(string label, IEnumerable<object> values, string display)
    {
        Text(label);
        var box = new ComboBox { ItemsSource = values.ToArray(), DisplayMemberPath = display,
            Padding = new Thickness(6), Margin = new Thickness(0, 0, 0, 6) };
        box.SelectedIndex = 0; content.Children.Add(box); return box;
    }
    private void Guard(Action action)
    {
        try { action(); } catch (Exception e) { Error(e); }
    }
    private void Error(Exception e)
    {
        status.Text = e.Message;
        MessageBox.Show(this, e.Message, "PCL Windows", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
    private async void Run(Func<CancellationToken, Task> action)
    {
        if (operation is not null) { status.Text = "已有任务正在运行。"; return; }
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        operation = cts;
        nav.IsEnabled = false; content.IsEnabled = false; launchSidebar.IsEnabled = false;
        try { status.Text = "正在处理…"; await action(cts.Token); if (status.Text == "正在处理…") status.Text = "完成"; }
        catch (OperationCanceledException) { status.Text = "任务已取消"; }
        catch (Exception e) { Error(e); }
        finally { operation = null; nav.IsEnabled = true; content.IsEnabled = true; launchSidebar.IsEnabled = true; }
    }
    private IProgress<string> Progress() => new Progress<string>(s => status.Text = s);
    private void Save() => store.Save(settings);
    private static void OpenDirectory(string path)
    {
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }
    private static void OpenUrl(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

    private void LaunchPage()
    {
        var instances = MinecraftService.Instances(settings.GameRoot);
        var selected = instances.FirstOrDefault(i => i.Name == settings.SelectedInstance) ?? instances.FirstOrDefault();
        var panel = new DockPanel { LastChildFill = true, Margin = new Thickness(20, 0, 20, 20) };
        launchSidebar.Children.Add(panel);
        var bottom = new StackPanel();
        DockPanel.SetDock(bottom, Dock.Bottom); panel.Children.Add(bottom);
        Button SidebarButton(string label, Action action, bool highlight = false)
        {
            var b = new Button { Content = label, Height = highlight ? 50 : 34, Margin = new Thickness(0, 5, 0, 5),
                Foreground = Brush(highlight ? "#0B5BCB" : "#343D4A"), Background = Brushes.White,
                BorderBrush = Brush(highlight ? "#0B5BCB" : "#87919E"), BorderThickness = new Thickness(1) };
            b.Click += (_, _) => Guard(action); bottom.Children.Add(b); return b;
        }
        SidebarButton(selected is null ? "下载游戏" : "启动游戏 · " + selected.Name, () =>
        {
            if (selected is null) { ShowPage("下载"); return; }
            settings.SelectedInstance = selected.Name; Save();
            Run(async ct =>
            {
                Player? player = await GetPlayer(ct);
                if (player is null) return;
                var process = GameLauncher.Start(settings, selected, player, Path.Combine(store.DataDirectory, "Logs"),
                    agent: await PrepareAgent(ct));
                status.Text = $"游戏已启动，进程 {process.Id}";
            });
        }, true);
        SidebarButton("实例选择", () =>
        {
            if (instances.Count == 0) { ShowPage("下载"); return; }
            var choices = new ComboBox { ItemsSource = instances, DisplayMemberPath = nameof(GameInstance.Name),
                SelectedItem = selected, Margin = new Thickness(14), Padding = new Thickness(6) };
            var ok = new Button { Content = "选择实例", Margin = new Thickness(14), Padding = new Thickness(8) };
            var box = new StackPanel(); box.Children.Add(choices); box.Children.Add(ok);
            var dialog = new Window { Owner = this, Title = "实例选择", Width = 370, Height = 155,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = box };
            ok.Click += (_, _) => dialog.DialogResult = true;
            if (dialog.ShowDialog() == true && choices.SelectedItem is GameInstance instance)
            { settings.SelectedInstance = instance.Name; Save(); ShowPage("启动"); }
        });
        SidebarButton("实例设置", () => { if (selected is not null) { settings.SelectedInstance = selected.Name; Save(); ShowPage("资源"); } else ShowPage("下载"); });
        var account = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        var avatar = new Border { Width = 64, Height = 64, Background = Brush("#96C0F9"), CornerRadius = new CornerRadius(5),
            Child = new TextBlock { Text = "▣", FontSize = 38, Foreground = Brush("#0B5BCB"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        account.Children.Add(avatar);
        account.Children.Add(new TextBlock { Text = settings.AccountMode == "微软" ? settings.MicrosoftProfileName ?? "微软账号" :
            settings.AccountMode == "第三方" ? LoadYgg()?.Profile.Name ?? "第三方账号" : settings.PlayerName,
            FontSize = 16, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 3) });
        account.Children.Add(new TextBlock { Text = settings.AccountMode + "账号 · 点击切换", FontSize = 12,
            Foreground = Brush("#737373"), HorizontalAlignment = HorizontalAlignment.Center });
        account.Cursor = System.Windows.Input.Cursors.Hand;
        account.MouseLeftButtonUp += (_, _) => ShowPage("设置");
        panel.Children.Add(account);
    }

    private async Task<Player?> GetPlayer(CancellationToken ct)
    {
        if (settings.AccountMode == "第三方")
        {
            var session = LoadYgg() ?? throw new InvalidOperationException("请先登录第三方账号。");
            session = await ygg.RefreshAsync(session, ct);
            SaveYgg(session);
            return new Player(session.Profile.Name, session.Profile.Id, session.AccessToken, false);
        }
        if (settings.AccountMode == "离线")
        {
            if (MessageBox.Show(this, "当前使用离线账号。Minecraft Java 正版可获得完整的联机与皮肤服务。请支持正版购买。是否继续启动？",
                "正版购买提醒", MessageBoxButton.YesNo, MessageBoxImage.Information) != MessageBoxResult.Yes) return null;
            return GameLauncher.OfflinePlayer(settings.PlayerName);
        }
        if (microsoftPlayer is not null && DateTime.UtcNow - microsoftAuthenticatedAt < TimeSpan.FromMinutes(45)) return microsoftPlayer;
        string? refresh = TokenVault.Load(tokenPath);
        if (refresh is not null)
        {
            var session = await login.RefreshAsync(refresh, ct);
            TokenVault.Save(tokenPath, session.RefreshToken);
            microsoftAuthenticatedAt = DateTime.UtcNow;
        return microsoftPlayer = session.Player;
        }
        throw new InvalidOperationException("请先登录微软账号。");
    }

    private string YggPath => Path.Combine(store.DataDirectory, "yggdrasil.dat");
    private YggLogin? LoadYgg() => TokenVault.Load(YggPath) is string json ? JsonSerializer.Deserialize<YggLogin>(json) : null;
    private void SaveYgg(YggLogin session) => TokenVault.Save(YggPath, JsonSerializer.Serialize(session));
    private async Task<AuthAgent?> PrepareAgent(CancellationToken ct)
    {
        if (settings.AccountMode != "第三方") return null;
        return await ygg.AgentAsync(LoadYgg() ?? throw new InvalidOperationException("请先登录第三方账号。"),
            Path.Combine(store.DataDirectory, "Authlib"), ct);
    }

    private YggProfile? ChooseProfile(IReadOnlyList<YggProfile> profiles)
    {
        if (profiles.Count == 1) return profiles[0];
        var choices = new ComboBox { ItemsSource = profiles, DisplayMemberPath = nameof(YggProfile.Name), SelectedIndex = 0, Margin = new Thickness(12) };
        var ok = new Button { Content = "选择角色", Margin = new Thickness(12), Padding = new Thickness(8) };
        var panel = new StackPanel(); panel.Children.Add(choices); panel.Children.Add(ok);
        var dialog = new Window { Owner = this, Title = "选择角色", Width = 360, Height = 150, WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = panel };
        ok.Click += (_, _) => dialog.DialogResult = true;
        return dialog.ShowDialog() == true ? choices.SelectedItem as YggProfile : null;
    }

    private void ThirdPartyPage()
    {
        content.Children.Clear(); Heading("第三方认证");
        Button("返回设置", () => ShowPage("设置"));
        Text("仅向你信任的 HTTPS 认证服务发送账号和密码。密码不会保存。");
        var server = Field("认证服务器 HTTPS 地址", LoadYgg()?.Server ?? "");
        var username = Field("账号");
        Text("密码"); var password = new PasswordBox { Padding = new Thickness(6) }; content.Children.Add(password);
        Button("登录并启用", () =>
        {
            string address = server.Text.Trim(), user = username.Text, pass = password.Password;
            password.Clear();
            Run(async ct =>
            {
                var auth = await ygg.AuthenticateAsync(address, user, pass, ct);
                var profile = ChooseProfile(auth.Profiles);
                if (profile is null) return;
                var session = await ygg.SelectAsync(auth.Server, auth.AccessToken, auth.ClientToken, profile, ct);
                SaveYgg(session); settings.AccountMode = "第三方"; Save();
                status.Text = "第三方账号已登录：" + profile.Name;
            });
        });
        Button("移除第三方账号", () =>
        {
            if (File.Exists(YggPath)) File.Delete(YggPath);
            if (settings.AccountMode == "第三方") { settings.AccountMode = "离线"; Save(); }
            status.Text = "账号已移除";
        });
    }

    private void DownloadPage()
    {
        Text("从 Mojang 获取版本清单。安装需要下载客户端、依赖和资源文件。");
        Button("刷新版本列表", () => Run(async ct =>
        {
            versions = await minecraft.VersionsAsync(ct);
            if (page == "下载") ShowPage("下载");
            status.Text = $"已获取 {versions.Count} 个版本";
        }));
        if (versions.Count == 0) return;
        var all = new CheckBox { Content = "显示快照和历史版本", Margin = new Thickness(0, 8, 0, 8) };
        content.Children.Add(all);
        var box = Combo("Minecraft 版本", versions.Where(v => v.Type == "release").Take(100), nameof(GameVersion.Id));
        all.Checked += (_, _) => { box.ItemsSource = versions; box.SelectedIndex = 0; };
        all.Unchecked += (_, _) => { box.ItemsSource = versions.Where(v => v.Type == "release").Take(100).ToArray(); box.SelectedIndex = 0; };
        var name = Field("实例名称", versions.FirstOrDefault(v => v.Type == "release")?.Id ?? "");
        box.SelectionChanged += (_, _) => { if (box.SelectedItem is GameVersion v) name.Text = v.Id; };
        var loader = Combo("加载器", new[] { "原版", "Fabric", "Forge", "NeoForge" }, "");
        var loaderVersions = new ComboBox { Padding = new Thickness(6) };
        Button("获取 Forge / NeoForge 版本", () =>
        {
            string selectedLoader = loader.SelectedItem?.ToString() ?? "";
            if (selectedLoader is not ("Forge" or "NeoForge")) throw new ArgumentException("请先选择 Forge 或 NeoForge。");
            if (box.SelectedItem is not GameVersion selectedGame) return;
            Run(async ct =>
            {
                var found = await loaders.VersionsAsync(selectedLoader, selectedGame.Id, ct);
                loaderVersions.ItemsSource = found; loaderVersions.SelectedIndex = found.Count > 0 ? 0 : -1;
                status.Text = $"找到 {found.Count} 个加载器版本";
            });
        });
        Text("Forge / NeoForge 版本"); content.Children.Add(loaderVersions);
        void ClearLoaderVersions() { loaderVersions.ItemsSource = null; }
        box.SelectionChanged += (_, _) => ClearLoaderVersions();
        loader.SelectionChanged += (_, _) => ClearLoaderVersions();
        Button("安装实例", () =>
        {
            if (box.SelectedItem is not GameVersion version) return;
            string instanceName = name.Text; string selectedLoader = loader.SelectedItem?.ToString() ?? "原版";
            string? selectedLoaderVersion = loaderVersions.SelectedItem?.ToString();
            if (selectedLoader is "Forge" or "NeoForge" && selectedLoaderVersion is null)
                throw new ArgumentException("请先获取并选择加载器版本。");
            Run(async ct =>
            {
                var instance = selectedLoader is "Forge" or "NeoForge"
                    ? await loaders.InstallAsync(settings.GameRoot, version, instanceName, selectedLoader, selectedLoaderVersion!, settings.JavaPath, Progress(), ct)
                    : await minecraft.InstallAsync(settings.GameRoot, version, instanceName, selectedLoader == "Fabric", Progress(), ct);
                settings.SelectedInstance = instance.Name; Save();
                status.Text = "安装完成：" + instance.Name;
            });
        });
        Button("导入整合包", () =>
        {
            var dialog = new OpenFileDialog { Filter = "整合包|*.mrpack;*.zip|Modrinth|*.mrpack|CurseForge|*.zip" };
            if (dialog.ShowDialog(this) != true) return;
            string file = dialog.FileName; string instanceName = name.Text;
            Run(async ct =>
            {
                settings.SelectedInstance = Path.GetExtension(file).Equals(".zip", StringComparison.OrdinalIgnoreCase)
                    ? await new CursePackImport(minecraft, loaders, curse, mods).ImportAsync(file, settings.GameRoot, instanceName, settings.JavaPath, CurseKey(), Progress(), ct)
                    : await mods.ImportPackAsync(file, settings.GameRoot, instanceName, minecraft, Progress(), ct, loaders, settings.JavaPath);
                Save(); status.Text = "整合包导入完成";
            });
        });
    }

    private void ResourcePage()
    {
        var instances = MinecraftService.Instances(settings.GameRoot);
        if (instances.Count == 0) { Text("请先安装游戏实例。"); return; }
        var target = Combo("目标实例", instances, nameof(GameInstance.Name));
        var current = instances.FirstOrDefault(i => i.Name == settings.SelectedInstance);
        if (current is not null) target.SelectedItem = current;
        var provider = Combo("资源来源", new[] { "Modrinth", "CurseForge" }, "");
        var type = Combo("资源类型", new[] { "mod", "resourcepack", "shader", "modpack" }, "");
        var query = Field("搜索关键词");
        var results = new ComboBox { Padding = new Thickness(6), DisplayMemberPath = nameof(ModProject.Title) };
        var releases = new ComboBox { Padding = new Thickness(6), DisplayMemberPath = nameof(ModVersion.Name) };
        Button("搜索", () => Run(async ct =>
        {
            string kind = type.SelectedItem?.ToString() ?? "mod";
            var found = provider.SelectedItem?.ToString() == "CurseForge"
                ? await curse.SearchAsync(query.Text, kind, CurseKey(), ct)
                : await mods.SearchAsync(query.Text, kind, ct);
            results.ItemsSource = found; results.SelectedIndex = found.Count > 0 ? 0 : -1;
            releases.ItemsSource = null; status.Text = $"找到 {found.Count} 项";
        }));
        Text("项目"); content.Children.Add(results);
        Button("获取兼容版本", () =>
        {
            if (results.SelectedItem is not ModProject project || target.SelectedItem is not GameInstance instance) return;
            Run(async ct =>
            {
                var found = project.Id.StartsWith("cf:")
                    ? await curse.VersionsAsync(project.Id, CurseKey(), ct)
                    : await mods.VersionsAsync(project.Id, ct);
                var compatible = found.Where(v => v.GameVersions.Contains(instance.GameVersion) &&
                    (project.Type != "mod" || ((instance.Loader.StartsWith("Fabric") && v.Loaders.Contains("fabric")) ||
                        (instance.Loader.StartsWith("Forge") && v.Loaders.Contains("forge")) ||
                        (instance.Loader.StartsWith("NeoForge") && v.Loaders.Contains("neoforge"))))).ToArray();
                releases.ItemsSource = compatible; releases.SelectedIndex = compatible.Length > 0 ? 0 : -1;
                status.Text = $"兼容版本 {compatible.Length} 个";
            });
        });
        Text("版本"); content.Children.Add(releases);
        Button("安装资源", () =>
        {
            if (target.SelectedItem is not GameInstance instance || releases.SelectedItem is not ModVersion version) return;
            string? kind = (results.SelectedItem as ModProject)?.Type;
            if (kind == "modpack") { Text("请下载 .mrpack 后从下载页面导入。"); return; }
            string folder = kind switch { "mod" => "mods", "resourcepack" => "resourcepacks", "shader" => "shaderpacks", _ => throw new InvalidOperationException() };
            var file = version.Files.FirstOrDefault(f => f.Name.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) ||
                f.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) ?? throw new InvalidDataException("没有可安装的文件。");
            Run(async ct =>
            {
                await mods.InstallFileAsync(file, Path.Combine(instance.Directory, folder), ct);
                status.Text = "已安装：" + file.Name;
            });
        });
        Button("打开模组目录", () => { if (target.SelectedItem is GameInstance i) OpenDirectory(Path.Combine(i.Directory, "mods")); });
        Button("导出实例整合包", () =>
        {
            if (target.SelectedItem is not GameInstance instance) return;
            var dialog = new SaveFileDialog { Filter = "Modrinth 整合包|*.mrpack|CurseForge 整合包|*.zip|资源压缩包|*.zip", FileName = instance.Name + ".mrpack" };
            if (dialog.ShowDialog(this) != true) return;
            string destination = dialog.FileName;
            Run(async ct =>
            {
                var exporter = new PackExport(new Downloads(http));
                var format = dialog.FilterIndex switch { 1 => PackFormat.Modrinth, 2 => PackFormat.CurseForge, _ => PackFormat.Zip };
                await exporter.ExportAsync(instance, destination, format, Progress(), ct, curse, format == PackFormat.CurseForge ? CurseKey() : null);
                status.Text = "整合包已导出";
            });
        });
        Button("检查模组更新", () =>
        {
            if (target.SelectedItem is not GameInstance instance) return;
            Run(async ct =>
            {
                var modrinth = await updates.CheckAsync(instance, ct);
                var curseUpdates = await updates.CheckCurseAsync(instance, curse, CurseKey(), modrinth, ct);
                var found = modrinth.Concat(curseUpdates).ToArray();
                if (found.Length == 0) { status.Text = "没有找到兼容更新"; return; }
                string details = string.Join("\n", found.Select(u => $"{u.OldFile}  {u.OldVersion} → {u.NewVersion}"));
                if (MessageBox.Show(this, details + "\n\n备份并更新以上模组？", "模组更新", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
                await updates.ApplyAsync(instance, found, ct);
                status.Text = $"已更新 {found.Length} 个模组";
            });
        });
        Button("撤回最近一次模组更新", () =>
        {
            if (target.SelectedItem is not GameInstance instance) return;
            if (MessageBox.Show(this, "恢复最近一次更新前的模组文件？", "撤回更新", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
            {
                updates.UndoLatest(instance); status.Text = "已恢复备份";
            }
        });
        Button("管理已安装资源", () =>
        {
            if (target.SelectedItem is not GameInstance instance) return;
            ManageResources(instance);
        });
    }

    private void ManageResources(GameInstance instance)
    {
        content.Children.Clear(); Heading("已安装资源 · " + instance.Name);
        Button("返回资源页面", () => ShowPage("资源"));
        var files = new List<string>();
        foreach (string folder in new[] { "mods", "resourcepacks", "shaderpacks" })
        {
            string path = Path.Combine(instance.Directory, folder);
            if (Directory.Exists(path)) files.AddRange(Directory.GetFiles(path).Where(f => !f.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase)));
        }
        if (files.Count == 0) Text("没有启用的资源。");
        Text("选择文件后可停用或恢复。");
        var list = new ListBox { ItemsSource = files, SelectedIndex = 0, Height = 220 };
        content.Children.Add(list);
        Button("停用所选文件", () =>
        {
            if (list.SelectedItem is not string file) return;
            File.Move(file, file + ".disabled"); ManageResources(instance);
        });
        Button("查看已停用文件", () =>
        {
            content.Children.Clear(); Heading("已停用资源");
            Button("返回管理", () => ManageResources(instance));
            foreach (string folder in new[] { "mods", "resourcepacks", "shaderpacks" })
            {
                string path = Path.Combine(instance.Directory, folder);
                if (!Directory.Exists(path)) continue;
                foreach (string file in Directory.GetFiles(path, "*.disabled"))
                    Button("恢复 " + Path.GetFileName(file), () => { File.Move(file, file[..^9]); ManageResources(instance); });
            }
        });
    }

    private void MultiplayerPage()
    {
        Text("使用 Minecraft Java 服务器地址直接加入。服务器需要与实例版本及模组兼容。");
        var instances = MinecraftService.Instances(settings.GameRoot);
        var box = Combo("游戏实例", instances, nameof(GameInstance.Name));
        var address = Field("服务器地址（例如 example.org:25565）");
        Button("连接服务器", () =>
        {
            if (box.SelectedItem is not GameInstance instance) throw new InvalidOperationException("请先安装实例。");
            string host = address.Text.Trim();
            if (string.IsNullOrEmpty(host) || host.Any(char.IsWhiteSpace) || host.StartsWith('-')) throw new ArgumentException("服务器地址无效。");
            Run(async ct =>
            {
                var player = await GetPlayer(ct);
                if (player is null) return;
                var process = GameLauncher.Start(settings, instance, player, Path.Combine(store.DataDirectory, "Logs"), host, await PrepareAgent(ct));
                status.Text = $"游戏已启动，进程 {process.Id}";
            });
        });
    }

    private string CurseKey()
    {
        string? env = Environment.GetEnvironmentVariable("PCLMAC_CURSE_FORGE_API_KEY");
        if (!string.IsNullOrWhiteSpace(env)) return env.Trim();
        string file = Path.Combine(AppContext.BaseDirectory, "Resources", "Secrets.properties");
        if (!File.Exists(file)) return "";
        return File.ReadLines(file).Select(line => line.Split('=', 2))
            .Where(parts => parts.Length == 2 && parts[0].Trim() == "CURSE_FORGE_API_KEY")
            .Select(parts => parts[1].Trim()).FirstOrDefault() ?? "";
    }

    private async Task<Player> RequireMicrosoft(CancellationToken ct)
    {
        if (microsoftPlayer is not null && DateTime.UtcNow - microsoftAuthenticatedAt < TimeSpan.FromMinutes(45)) return microsoftPlayer;
        string? refresh = TokenVault.Load(tokenPath);
        if (refresh is null) throw new InvalidOperationException("请先登录微软账号。");
        var session = await login.RefreshAsync(refresh, ct);
        TokenVault.Save(tokenPath, session.RefreshToken);
        microsoftAuthenticatedAt = DateTime.UtcNow;
        return microsoftPlayer = session.Player;
    }

    private void ProfilePage()
    {
        content.Children.Clear(); Heading("皮肤与披风");
        Button("返回设置", () => ShowPage("设置"));
        var slim = new CheckBox { Content = "纤细模型（Alex）", Margin = new Thickness(0, 8, 0, 8) };
        content.Children.Add(slim);
        Button("上传 PNG 皮肤", () =>
        {
            var dialog = new OpenFileDialog { Filter = "PNG 图片|*.png" };
            if (dialog.ShowDialog(this) != true) return;
            string file = dialog.FileName; bool model = slim.IsChecked == true;
            Run(async ct =>
            {
                var player = await RequireMicrosoft(ct);
                await profiles.SetSkinAsync(player.AccessToken, file, model, ct);
                status.Text = "皮肤已更新";
            });
        });
        var capes = new ComboBox { DisplayMemberPath = nameof(PlayerCape.Name), Padding = new Thickness(6) };
        Button("获取账号披风", () => Run(async ct =>
        {
            var player = await RequireMicrosoft(ct);
            var list = await profiles.CapesAsync(player.AccessToken, ct);
            capes.ItemsSource = list; capes.SelectedIndex = list.Count > 0 ? 0 : -1;
        }));
        Text("披风"); content.Children.Add(capes);
        Button("启用披风", () => Run(async ct =>
        {
            if (capes.SelectedItem is not PlayerCape cape) throw new InvalidOperationException("请选择披风。");
            var player = await RequireMicrosoft(ct);
            await profiles.SetCapeAsync(player.AccessToken, cape.Id, ct); status.Text = "披风已更新";
        }));
        Button("隐藏披风", () => Run(async ct =>
        {
            var player = await RequireMicrosoft(ct);
            await profiles.SetCapeAsync(player.AccessToken, null, ct); status.Text = "披风已隐藏";
        }));
    }

    private void SettingsPage()
    {
        var root = Field("游戏根目录", settings.GameRoot);
        var java = Field("Java 可执行文件", settings.JavaPath);
        Button("选择 Java", () =>
        {
            var dialog = new OpenFileDialog { Filter = "Java|java.exe;javaw.exe|可执行文件|*.exe" };
            if (dialog.ShowDialog(this) == true) java.Text = dialog.FileName;
        });
        Button("自动查找 Java", () =>
        {
            var found = LauncherStore.FindJava();
            if (found.Count == 0) throw new FileNotFoundException("未找到 Java，请安装适合游戏版本的 Java 后手动选择。");
            java.Text = found[0]; status.Text = "已选择：" + found[0];
        });
        var javaVersions = new ComboBox { Padding = new Thickness(6), DisplayMemberPath = nameof(JavaRelease.Display) };
        Button("获取 Mojang Java 版本", () => Run(async ct =>
        {
            var releases = await runtimes.ReleasesAsync(ct);
            javaVersions.ItemsSource = releases; javaVersions.SelectedIndex = releases.Count > 0 ? 0 : -1;
            status.Text = "Java 版本列表已获取";
        }));
        Text("Mojang Java 运行时"); content.Children.Add(javaVersions);
        Button("安装并选择 Java", () =>
        {
            if (javaVersions.SelectedItem is not JavaRelease release) throw new ArgumentException("请先获取并选择 Java 版本。");
            Run(async ct =>
            {
                java.Text = await runtimes.InstallAsync(release, Path.Combine(store.DataDirectory, "Runtimes"), Progress(), ct);
                status.Text = "Java 已安装，请保存设置";
            });
        });
        var memory = Field("最大内存（MB）", settings.MemoryMb.ToString());
        var player = Field("离线玩家名称", settings.PlayerName);
        var mode = Combo("启动账号类型", new[] { "离线", "微软", "第三方" }, "");
        mode.SelectedItem = settings.AccountMode;
        Button("保存设置", () =>
        {
            if (!int.TryParse(memory.Text, out int mb) || mb is < 512 or > 65536) throw new ArgumentException("内存须为 512 至 65536 MB。");
            if (string.IsNullOrWhiteSpace(root.Text)) throw new ArgumentException("请输入游戏目录。");
            GameLauncher.OfflinePlayer(player.Text);
            settings.GameRoot = Path.GetFullPath(root.Text); settings.JavaPath = java.Text.Trim();
            settings.MemoryMb = mb; settings.PlayerName = player.Text; settings.AccountMode = mode.SelectedItem?.ToString() ?? "离线"; Save(); status.Text = "设置已保存";
        });
        Heading("微软账号");
        Text(File.Exists(tokenPath) ? "已保存微软账号：" + settings.MicrosoftProfileName : "当前未登录微软账号。");
        Button("登录微软账号", () => Run(async ct =>
        {
            var code = await login.BeginAsync(ct);
            var result = MessageBox.Show(this, $"请在微软登录页面输入验证码 {code.Code}。点击确定后打开浏览器并复制验证码。", "设备登录", MessageBoxButton.OKCancel);
            if (result != MessageBoxResult.OK) return;
            Clipboard.SetText(code.Code); OpenUrl(code.VerificationUri);
            var session = await login.CompleteAsync(code, ct);
            TokenVault.Save(tokenPath, session.RefreshToken); microsoftPlayer = session.Player; microsoftAuthenticatedAt = DateTime.UtcNow;
            settings.MicrosoftProfileName = session.Player.Name; settings.MicrosoftProfileId = session.Player.Id; settings.AccountMode = "微软"; Save();
            status.Text = "登录成功：" + session.Player.Name;
            if (page == "设置") ShowPage("设置");
        }));
        Button("第三方账号", ThirdPartyPage);
        Button("皮肤与披风", ProfilePage);
        Button("退出微软账号", () =>
        {
            if (File.Exists(tokenPath)) File.Delete(tokenPath);
            microsoftPlayer = null; settings.MicrosoftProfileName = null; settings.MicrosoftProfileId = null;
            if (settings.AccountMode == "微软") settings.AccountMode = "离线"; Save(); ShowPage("设置");
        });
    }

    private void AboutPage()
    {
        Text("Plain Craft Launcher (PCL) Windows 社区移植版");
        Text("第三方基于 PCL 独立开发的移植项目。");
        Button("龙腾猫跃 · PCL 原作者与赞助", () => OpenUrl("https://afdian.com/a/LTCat"));
        Text("参考 PCL.Mac XE、PCL.Mac.Refactor / Cylorine Studio。");
        Button("PCL 原项目", () => OpenUrl("https://github.com/Meloong-Git/PCL"));
        Button("PCL.Mac XE 原项目", () => OpenUrl("https://github.com/AaronXieA/PCL.Mac-XE"));
        Text("许可文件随源码保存在 licenses 目录。Minecraft 及相关商标属于其各自权利人。");
    }
}
