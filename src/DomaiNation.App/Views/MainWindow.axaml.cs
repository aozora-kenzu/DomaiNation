using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using DomaiNation.App.ViewModels;
using DomaiNation.Core.Models;
using DomaiNation.Core.Services.Storage;

namespace DomaiNation.App.Views;

public partial class MainWindow : Window
{
    private readonly MainWindowViewModel _vm = null!;
    private readonly PortableStorageService _storage = null!;
    private PixelPoint _lastNormalPosition;
    private Size _lastNormalSize = new(1360, 840);
    private bool _restoreMaximizedOnOpen;

    public MainWindow()
    {
        InitializeComponent();
    }

    public MainWindow(MainWindowViewModel viewModel, PortableStorageService storage)
    {
        InitializeComponent();

        _vm = viewModel;
        _storage = storage;
        DataContext = _vm;

        WireViewModelPlatformDelegates();
        ApplySavedWindowState();

        _vm.PropertyChanged += OnViewModelPropertyChanged;
        PropertyChanged += OnWindowPropertyChanged;
        PositionChanged += OnWindowPositionChanged;
        Opened += OnWindowOpened;
        Closing += OnWindowClosing;
        KeyDown += OnWindowKeyDown;
    }

    private void WireViewModelPlatformDelegates()
    {
        _vm.CopyToClipboardAsync = async text =>
        {
            if (Clipboard is not null)
            {
                await Clipboard.SetTextAsync(text);
            }
        };

        _vm.SaveTextFileDialogAsync = async (defaultName, filterLabel, content) =>
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export File",
                SuggestedFileName = defaultName,
                FileTypeChoices =
                [
                    new FilePickerFileType(filterLabel) { Patterns = ["*." + Path.GetExtension(defaultName).TrimStart('.')] },
                    FilePickerFileTypes.All
                ]
            });

            if (file is null) return null;
            await using var stream = await file.OpenWriteAsync();
            await using var writer = new StreamWriter(stream);
            await writer.WriteAsync(content);
            return file.Path.LocalPath;
        };

        _vm.OpenTextFileDialogAsync = async title =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = title,
                AllowMultiple = false,
                FileTypeFilter =
                [
                    new FilePickerFileType("DNS Files (*.txt, *.zone, *.json)") { Patterns = ["*.txt", "*.zone", "*.json"] },
                    FilePickerFileTypes.All
                ]
            });

            var file = files.FirstOrDefault();
            if (file is null) return null;
            await using var stream = await file.OpenReadAsync();
            using var reader = new StreamReader(stream);
            return await reader.ReadToEndAsync();
        };

        _vm.BrowseExeDialogAsync = async () =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Select cloudflared.exe",
                AllowMultiple = false,
                FileTypeFilter =
                [
                    new FilePickerFileType("Executable (*.exe)") { Patterns = ["*.exe"] },
                    FilePickerFileTypes.All
                ]
            });

            return files.FirstOrDefault()?.Path.LocalPath;
        };

        _vm.RequestApplicationShutdown = Close;
        _vm.ResetMainScroll = () => MainPageScroller.Offset = new Vector(0, 0);
    }

    private void ApplySavedWindowState()
    {
        var saved = _storage.LoadWindowStateSync();

        var width = Math.Clamp(saved.Width, MinWidth, 3840);
        var height = Math.Clamp(saved.Height, MinHeight, 2160);
        Width = width;
        Height = height;
        _lastNormalSize = new Size(width, height);

        if (saved.X.HasValue && saved.Y.HasValue && IsPositionOnAnyScreen(saved.X.Value, saved.Y.Value))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = new PixelPoint(saved.X.Value, saved.Y.Value);
            _lastNormalPosition = Position;
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        _vm.SidebarCollapsed = saved.SidebarCollapsed;
        _vm.InspectorVisible = saved.InspectorVisible;
        _vm.LogDrawerVisible = saved.LogDrawerVisible;
        _vm.TreeWorkspaceExpanded = saved.TreeWorkspaceExpanded;
        _vm.TreeActiveDomainExpanded = saved.TreeActiveDomainExpanded;
        _vm.TreeSystemExpanded = saved.TreeSystemExpanded;
        SyncSidebarWidth();

        // Jika ditutup dalam status Maximized, wajib langsung terbuka dalam keadaan Maximized
        if (saved.IsMaximized)
        {
            _restoreMaximizedOnOpen = true;
            WindowState = WindowState.Maximized;
            _vm.IsMaximized = true;
        }
    }

    private bool IsPositionOnAnyScreen(int x, int y)
    {
        try
        {
            var screens = Screens?.All;
            if (screens is null || screens.Count == 0)
            {
                return x > -2000 && y > -2000;
            }

            // Pastikan minimal sudut kiri-atas jendela (dengan margin 80px) berada di dalam area kerja monitor aktif
            var anchor = new PixelPoint(x + 80, y + 40);
            return screens.Any(s => s.WorkingArea.Contains(anchor));
        }
        catch
        {
            return x > -2000 && y > -2000;
        }
    }

    private async void OnWindowOpened(object? sender, EventArgs e)
    {
        if (_restoreMaximizedOnOpen && WindowState != WindowState.Maximized)
        {
            WindowState = WindowState.Maximized;
            _vm.IsMaximized = true;
        }

        await _vm.InitializeAsync();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainWindowViewModel.SidebarCollapsed))
        {
            SyncSidebarWidth();
        }
        else if (e.PropertyName == nameof(MainWindowViewModel.IsDomainPickerOpen) && _vm.IsDomainPickerOpen)
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() => DomainPickerSearchBox?.Focus());
        }
        else if (e.PropertyName == nameof(MainWindowViewModel.IsCommandPaletteOpen) && _vm.IsCommandPaletteOpen)
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() => ModalOverlays?.FocusCommandPaletteSearch());
        }
    }

    private void SyncSidebarWidth()
    {
        SidebarBorder.Width = _vm.SidebarCollapsed ? 58 : 248;
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == WindowStateProperty)
        {
            _vm.IsMaximized = WindowState == WindowState.Maximized;
        }
        else if ((e.Property == ClientSizeProperty || e.Property == WidthProperty || e.Property == HeightProperty) &&
                 WindowState == WindowState.Normal &&
                 Width >= MinWidth && Height >= MinHeight)
        {
            _lastNormalSize = new Size(Width, Height);
        }
    }

    private void OnWindowPositionChanged(object? sender, PixelPointEventArgs e)
    {
        if (WindowState == WindowState.Normal)
        {
            _lastNormalPosition = e.Point;
        }
    }

    private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        var state = new WindowStateData
        {
            Width = WindowState == WindowState.Normal ? Width : _lastNormalSize.Width,
            Height = WindowState == WindowState.Normal ? Height : _lastNormalSize.Height,
            X = WindowState == WindowState.Normal ? Position.X : _lastNormalPosition.X,
            Y = WindowState == WindowState.Normal ? Position.Y : _lastNormalPosition.Y,
            IsMaximized = WindowState == WindowState.Maximized,
            SidebarCollapsed = _vm.SidebarCollapsed,
            InspectorVisible = _vm.InspectorVisible,
            LogDrawerVisible = _vm.LogDrawerVisible,
            TreeWorkspaceExpanded = _vm.TreeWorkspaceExpanded,
            TreeActiveDomainExpanded = _vm.TreeActiveDomainExpanded,
            TreeSystemExpanded = _vm.TreeSystemExpanded
        };

        _storage.SaveWindowStateSync(state);
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.K)
        {
            _vm.ToggleCommandPalette();
            e.Handled = true;
            return;
        }

        if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.B)
        {
            _vm.SidebarCollapsed = !_vm.SidebarCollapsed;
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape && (_vm.HasAnyModalOpen || _vm.IsCommandPaletteOpen || _vm.IsDomainPickerOpen))
        {
            _vm.CloseAllModals();
            e.Handled = true;
        }
    }

    private void OnTitleBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (e.ClickCount == 2)
        {
            ToggleMaximizeRestore();
        }
        else
        {
            BeginMoveDrag(e);
        }
    }

    private void OnMinimizeClick(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximizeRestoreClick(object? sender, RoutedEventArgs e) => ToggleMaximizeRestore();

    private void ToggleMaximizeRestore()
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}
