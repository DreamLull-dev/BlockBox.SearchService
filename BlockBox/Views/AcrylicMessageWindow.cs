using BlockBox.Helpers;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using System;
using System.Threading.Tasks;
using Windows.Graphics;
using Windows.System;

namespace BlockBox.Views
{
    /// <summary>
    /// 纯 C# 的亚克力消息/确认窗口，不依赖 XAML 文件；供主动扫描确认与结果提示等使用。
    /// </summary>
    public sealed class AcrylicMessageWindow : Window
    {
        private readonly Window? _owner;
        private bool _isSized;

        public int Result { get; private set; }

        public AcrylicMessageWindow(
            string title,
            object content,
            string primaryText,
            string? cancelText = "取消",
            string? secondaryText = null,
            string? tertiaryText = null,
            int defaultResult = 0,
            Window? owner = null)
        {
            _owner = owner;
            Result = defaultResult;

            var root = new Grid
            {
                Padding = new Thickness(24),
                RowSpacing = 16,
                Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0))
            };
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Auto) });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Auto) });

            var titleText = new TextBlock
            {
                Text = LanguageService.Translate(title),
                FontSize = 20,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap
            };
            Grid.SetRow(titleText, 0);
            root.Children.Add(titleText);

            object messageContent = content is string text
                ? new TextBlock
                {
                    Text = LanguageService.Translate(text),
                    TextWrapping = TextWrapping.Wrap
                }
                : content;
            var presenter = new ContentPresenter { Content = messageContent };
            var scroll = new ScrollViewer
            {
                MaxHeight = 360,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = presenter
            };
            Grid.SetRow(scroll, 1);
            root.Children.Add(scroll);

            var buttonPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Spacing = 8
            };
            Grid.SetRow(buttonPanel, 2);
            root.Children.Add(buttonPanel);

            if (!string.IsNullOrWhiteSpace(cancelText))
            {
                var cancelButton = CreateButton(cancelText, 0, isSecondary: false);
                buttonPanel.Children.Add(cancelButton);
            }

            if (!string.IsNullOrWhiteSpace(secondaryText))
            {
                var secondaryButton = CreateButton(secondaryText, 2, isSecondary: true);
                buttonPanel.Children.Add(secondaryButton);
            }

            if (!string.IsNullOrWhiteSpace(tertiaryText))
            {
                var tertiaryButton = CreateButton(tertiaryText, 3, isSecondary: true);
                buttonPanel.Children.Add(tertiaryButton);
            }

            var primaryButton = CreateButton(primaryText, 1, isSecondary: false);
            buttonPanel.Children.Add(primaryButton);

            root.Loaded += (_, _) =>
            {
                if (_isSized) return;
                _isSized = true;
                try
                {
                    if (AppWindow.Presenter is OverlappedPresenter presenterState)
                    {
                        presenterState.IsResizable = false;
                        presenterState.IsMaximizable = false;
                        presenterState.IsMinimizable = false;
                    }

                    double scale = root.XamlRoot?.RasterizationScale ?? 1.0;
                    bool hasTertiary = !string.IsNullOrWhiteSpace(tertiaryText);
                    int width = (int)((hasTertiary ? 680 : 520) * scale);
                    int height = (int)(Math.Clamp(root.ActualHeight + 48, 220, 560) * scale);
                    AppWindow.Resize(new SizeInt32(width, height));
                    ModalWindowHelper.CenterOnOwner(_owner ?? App.MainWindow, this);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[亚克力消息窗口] 尺寸调整失败: {ex.Message}");
                }
                WindowFadeController.FadeAndScaleIn(this, root);
            };

            root.KeyDown += (_, e) =>
            {
                if (e.Key == VirtualKey.Escape)
                {
                    Result = 0;
                    WindowFadeController.CloseWithAnimation(this);
                    e.Handled = true;
                }
                else if (e.Key == VirtualKey.Enter)
                {
                    Result = 1;
                    WindowFadeController.CloseWithAnimation(this);
                    e.Handled = true;
                }
            };

            Content = root;
            WindowAcrylicHelper.Apply(this);
            ModalWindowHelper.ConfigureBorderlessWindow(this);
            WindowFadeController.Prepare(this);
        }

        private Button CreateButton(string text, int result, bool isSecondary)
        {
            var button = new Button
            {
                Content = LanguageService.Translate(text),
                MinWidth = isSecondary ? 140 : 80,
                Height = 32,
                CornerRadius = new CornerRadius(15)
            };
            button.Click += (_, _) =>
            {
                Result = result;
                WindowFadeController.CloseWithAnimation(this);
            };
            return button;
        }
    }
}
