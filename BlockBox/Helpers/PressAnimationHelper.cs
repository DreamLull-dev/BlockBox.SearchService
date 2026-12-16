using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using System;
using System.Runtime.CompilerServices;

namespace BlockBox.Helpers
{
    public static class PressAnimationHelper
    {
        private static readonly ConditionalWeakTable<UIElement, object> _attachedElements = new();
        private static readonly ConditionalWeakTable<UIElement, PressState> _states = new();

        /// <summary>
        /// 保留原有的“弹一下”动画入口，供没有指针事件场景的调用方继续使用。
        /// </summary>
        public static void PlayBounce(UIElement element, double scale = 1.05, double scaleDown = 1.0)
        {
            if (element == null) return;
            var state = GetOrCreateState(element, out var scaleTransform);
            StopPressAnimation(state);
            PlayBounceCore(scaleTransform, state, 0.8, scale, scaleDown, 80, 130, 160);
        }

        public static readonly DependencyProperty EnableBounceProperty =
            DependencyProperty.RegisterAttached(
                "EnableBounce",
                typeof(bool),
                typeof(PressAnimationHelper),
                new PropertyMetadata(false, OnEnableBounceChanged));

        public static void SetEnableBounce(DependencyObject obj, bool value)
            => obj.SetValue(EnableBounceProperty, value);

        public static bool GetEnableBounce(DependencyObject obj)
            => (bool)obj.GetValue(EnableBounceProperty);

        private static void OnEnableBounceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not UIElement element) return;
            if (!(bool)e.NewValue) return;

            if (_attachedElements.TryGetValue(element, out _)) return;
            _attachedElements.Add(element, new object());

            element.AddHandler(UIElement.PointerPressedEvent,
                new PointerEventHandler(OnPointerPressed), handledEventsToo: true);
            element.AddHandler(UIElement.PointerReleasedEvent,
                new PointerEventHandler(OnPointerReleased), handledEventsToo: true);
            element.AddHandler(UIElement.PointerCanceledEvent,
                new PointerEventHandler(OnPointerCanceled), handledEventsToo: true);
            element.AddHandler(UIElement.PointerCaptureLostEvent,
                new PointerEventHandler(OnPointerCaptureLost), handledEventsToo: true);
            if (element is FrameworkElement frameworkElement)
                frameworkElement.Unloaded += OnElementUnloaded;
        }

        private static void OnPointerPressed(object sender, PointerRoutedEventArgs e)
        {
            if (sender is not UIElement element) return;
            if (element is Control control && !control.IsEnabled) return;

            var point = e.GetCurrentPoint(element);
            if (e.Pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Mouse
                && !point.Properties.IsLeftButtonPressed)
                return;

            var state = GetOrCreateState(element, out var scaleTransform);
            StopPressAnimation(state);
            state.IsPressed = true;
            state.Animation = AnimateTo(scaleTransform, state, current => 0.8, TimeSpan.FromMilliseconds(80), null);
        }

        private static void OnPointerReleased(object sender, PointerRoutedEventArgs e)
        {
            if (sender is not UIElement element) return;
            if (!_states.TryGetValue(element, out var state) || !state.IsPressed) return;

            var scaleTransform = EnsureScaleTransform(element, out var transform);
            state.IsPressed = false;
            StopPressAnimation(state);

            var current = Math.Max(0.01, scaleTransform.ScaleX);
            var durationBounce = TimeSpan.FromMilliseconds(130);
            var durationBack = TimeSpan.FromMilliseconds(160);
            var sb = CreateReleaseStoryboard(scaleTransform, current,
                durationBounce, durationBack, state);
            state.Animation = sb;
            sb.Begin();
        }

        private static Storyboard CreateReleaseStoryboard(ScaleTransform scaleTransform, double current,
            TimeSpan bounce, TimeSpan back, PressState state)
        {
            var total = bounce + back;
            var sx = new DoubleAnimationUsingKeyFrames { Duration = total };
            var sy = new DoubleAnimationUsingKeyFrames { Duration = total };
            foreach (var animation in new[] { sx, sy })
            {
                animation.KeyFrames.Add(new EasingDoubleKeyFrame
                {
                    KeyTime = KeyTime.FromTimeSpan(TimeSpan.Zero),
                    Value = current
                });
                animation.KeyFrames.Add(new EasingDoubleKeyFrame
                {
                    KeyTime = KeyTime.FromTimeSpan(bounce),
                    Value = 1.05,
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
                animation.KeyFrames.Add(new EasingDoubleKeyFrame
                {
                    KeyTime = KeyTime.FromTimeSpan(total),
                    Value = 1.0,
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
                });
            }
            var storyboard = new Storyboard();
            Storyboard.SetTarget(sx, scaleTransform);
            Storyboard.SetTargetProperty(sx, "ScaleX");
            Storyboard.SetTarget(sy, scaleTransform);
            Storyboard.SetTargetProperty(sy, "ScaleY");
            storyboard.Children.Add(sx);
            storyboard.Children.Add(sy);
            storyboard.Completed += (_, _) =>
            {
                scaleTransform.ScaleX = 1.0;
                scaleTransform.ScaleY = 1.0;
                state.Animation = null;
            };
            return storyboard;
        }

        private static void OnPointerCanceled(object sender, PointerRoutedEventArgs e)
        {
            if (sender is UIElement element)
                CancelPress(element);
        }

        private static void OnPointerCaptureLost(object sender, PointerRoutedEventArgs e)
        {
            if (sender is UIElement element)
                CancelPress(element);
        }

        private static void OnElementUnloaded(object sender, RoutedEventArgs e)
        {
            if (sender is UIElement element)
                CancelPress(element);
        }

        private static void CancelPress(UIElement element)
        {
            if (!_states.TryGetValue(element, out var state) || !state.IsPressed) return;

            state.IsPressed = false;
            var scaleTransform = EnsureScaleTransform(element, out _);
            StopPressAnimation(state);
            state.Animation = AnimateTo(scaleTransform, state,
                current => 1.0, TimeSpan.FromMilliseconds(110), null);
        }

        private static PressState GetOrCreateState(UIElement element, out ScaleTransform scaleTransform)
        {
            scaleTransform = EnsureScaleTransform(element, out _);
            return _states.GetValue(element, _ => new PressState());
        }

        private static ScaleTransform EnsureScaleTransform(UIElement element, out ScaleTransform scaleTransform)
        {
            if (element.RenderTransform is ScaleTransform direct)
            {
                scaleTransform = direct;
                element.RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5);
                return scaleTransform;
            }

            if (element.RenderTransform is TransformGroup group)
            {
                foreach (var child in group.Children)
                {
                    if (child is ScaleTransform existing)
                    {
                        scaleTransform = existing;
                        element.RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5);
                        return scaleTransform;
                    }
                }

                scaleTransform = new ScaleTransform { ScaleX = 1, ScaleY = 1 };
                group.Children.Add(scaleTransform);
                element.RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5);
                return scaleTransform;
            }

            // 保留已有的平移等变换，而不是直接覆盖整个 RenderTransform。
            scaleTransform = new ScaleTransform { ScaleX = 1, ScaleY = 1 };
            if (element.RenderTransform is { } existingTransform)
            {
                var wrapped = new TransformGroup();
                wrapped.Children.Add(existingTransform);
                wrapped.Children.Add(scaleTransform);
                element.RenderTransform = wrapped;
            }
            else
            {
                element.RenderTransform = scaleTransform;
            }
            element.RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5);
            return scaleTransform;
        }

        private static void StopPressAnimation(PressState state)
        {
            if (state.Animation != null)
            {
                state.Animation.Stop();
                state.Animation = null;
            }
        }

        private static Storyboard AnimateTo(ScaleTransform scaleTransform, PressState state,
            Func<double, double> target, TimeSpan duration, Action? completed)
        {
            var from = Math.Max(0.01, scaleTransform.ScaleX);
            var to = target(from);
            var sb = new Storyboard();

            var sx = new DoubleAnimation
            {
                From = from,
                To = to,
                Duration = duration,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            var sy = new DoubleAnimation
            {
                From = from,
                To = to,
                Duration = duration,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(sx, scaleTransform);
            Storyboard.SetTargetProperty(sx, "ScaleX");
            Storyboard.SetTarget(sy, scaleTransform);
            Storyboard.SetTargetProperty(sy, "ScaleY");
            sb.Children.Add(sx);
            sb.Children.Add(sy);
            sb.Completed += (_, _) =>
            {
                scaleTransform.ScaleX = to;
                scaleTransform.ScaleY = to;
                state.Animation = null;
                completed?.Invoke();
            };
            sb.Begin();
            return sb;
        }

        private static void PlayBounceCore(ScaleTransform scaleTransform, PressState state,
            double start, double peak, double end, int pressMs, int bounceMs, int settleMs)
        {
            var sb = new Storyboard();
            var duration = TimeSpan.FromMilliseconds(pressMs + bounceMs + settleMs);
            var sx = new DoubleAnimationUsingKeyFrames { Duration = duration };
            var sy = new DoubleAnimationUsingKeyFrames { Duration = duration };

            foreach (var animation in new[] { sx, sy })
            {
                animation.KeyFrames.Add(new EasingDoubleKeyFrame
                {
                    KeyTime = KeyTime.FromTimeSpan(TimeSpan.Zero),
                    Value = start
                });
                animation.KeyFrames.Add(new EasingDoubleKeyFrame
                {
                    KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(pressMs)),
                    Value = peak,
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
                animation.KeyFrames.Add(new EasingDoubleKeyFrame
                {
                    KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(pressMs + bounceMs)),
                    Value = end,
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
                });
            }

            Storyboard.SetTarget(sx, scaleTransform);
            Storyboard.SetTargetProperty(sx, "ScaleX");
            Storyboard.SetTarget(sy, scaleTransform);
            Storyboard.SetTargetProperty(sy, "ScaleY");
            sb.Children.Add(sx);
            sb.Children.Add(sy);
            sb.Completed += (_, _) =>
            {
                scaleTransform.ScaleX = end;
                scaleTransform.ScaleY = end;
                state.Animation = null;
            };
            state.Animation = sb;
            sb.Begin();
        }

        private sealed class PressState
        {
            public bool IsPressed { get; set; }
            public Storyboard? Animation { get; set; }
        }
    }
}
