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

        public static void PlayBounce(UIElement element, double scale = 1.07, double scaleDown = 1.0)
        {
            if (element == null) return;
            var state = GetOrCreateState(element, out var scaleTransform);
            StopAnimation(state);
            int version = state.Version;
            PlayBounceCore(scaleTransform, state, version, 0.92, scale, scaleDown, 80, 130, 160);
        }

        /// <summary>立即终止并还原某个元素的按压状态，用于动态元素回收/换数据。</summary>
        public static void Reset(UIElement element)
        {
            if (element == null) return;
            if (!_states.TryGetValue(element, out var state)) return;

            state.IsPressed = false;
            state.PointerId = 0;
            state.HasCapture = false;
            StopAnimation(state);
            DetachRootFallback(state);

            if (state.ScaleTransform != null)
            {
                state.ScaleTransform.ScaleX = 1.0;
                state.ScaleTransform.ScaleY = 1.0;
            }
        }

        /// <summary>递归重置树内所有已绑定按压动画的元素。</summary>
        public static void ResetTree(DependencyObject root)
        {
            if (root == null) return;
            if (root is UIElement element && _states.TryGetValue(element, out _))
                Reset(element);

            if (root is Panel panel)
            {
                foreach (var child in panel.Children)
                    if (child is DependencyObject childObject)
                        ResetTree(childObject);
            }
            else if (root is Border border && border.Child is DependencyObject borderChild)
            {
                ResetTree(borderChild);
            }
            else if (root is ContentControl contentControl
                     && contentControl.Content is DependencyObject content)
            {
                ResetTree(content);
            }

            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is DependencyObject childObject)
                    ResetTree(childObject);
            }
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
            if (!(bool)e.NewValue)
            {
                Reset(element);
                return;
            }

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
            {
                frameworkElement.Unloaded += OnElementUnloaded;
                frameworkElement.DataContextChanged += OnElementDataContextChanged;
            }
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
            if (state.IsPressed)
                FinishPress(element, state, rebound: false);

            StopAnimation(state);
            int version = state.Version;
            state.IsPressed = true;
            state.PointerId = e.Pointer.PointerId;

            // CapturePointer 可能同步触发父级抢占捕获 / PointerCaptureLost / DataContextChanged。
            // 这些事件会递增 Version 并把 IsPressed 复位；只有本次按压仍然有效时才继续播放 0.92 动画。
            bool captured = element.CapturePointer(e.Pointer);
            if (!state.IsPressed || state.Version != version || state.PointerId != e.Pointer.PointerId)
                return;

            state.HasCapture = captured;
            // 无论捕获是否成功都挂根节点兜底：捕获成功后也可能被父容器或虚拟化元素抢走。
            AttachRootFallback(element, state);

            var from = Math.Max(0.01, scaleTransform.ScaleX);
            AnimateTo(scaleTransform, state, version, from, 0.92,
                TimeSpan.FromMilliseconds(80), null);
        }

        private static void OnPointerReleased(object sender, PointerRoutedEventArgs e)
        {
            if (sender is not UIElement element) return;
            if (!_states.TryGetValue(element, out var state) || !state.IsPressed) return;
            if (state.PointerId != 0 && state.PointerId != e.Pointer.PointerId) return;

            FinishPress(element, state, rebound: true);
        }

        private static void OnPointerCanceled(object sender, PointerRoutedEventArgs e)
        {
            if (sender is UIElement element)
                CancelPress(element);
        }

        private static void OnPointerCaptureLost(object sender, PointerRoutedEventArgs e)
        {
            if (sender is not UIElement element) return;
            if (!_states.TryGetValue(element, out var state) || !state.IsPressed) return;
            if (state.PointerId != 0 && state.PointerId != e.Pointer.PointerId) return;

            var point = e.GetCurrentPoint(element);
            bool released = !point.IsInContact
                || (e.Pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Mouse
                    && !point.Properties.IsLeftButtonPressed);

            // ButtonBase 释放捕获时可能先触发 CaptureLost 再触发 Released：
            // 此时指针已经松开，应走 1.07 回弹；如果指针仍按住（被父控件抢走捕获），
            // 则复位到 1，等待后续手势，不允许卡在 0.92。
            FinishPress(element, state, rebound: released);
        }

        private static void OnElementUnloaded(object sender, RoutedEventArgs e)
        {
            if (sender is UIElement element)
                Reset(element);
        }

        private static void OnElementDataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
        {
            Reset(sender);
        }

        private static void CancelPress(UIElement element)
        {
            if (!_states.TryGetValue(element, out var state) || !state.IsPressed) return;
            FinishPress(element, state, rebound: false);
        }

        private static void FinishPress(UIElement element, PressState state, bool rebound)
        {
            if (!state.IsPressed) return;
            state.IsPressed = false;
            state.PointerId = 0;
            state.HasCapture = false;
            DetachRootFallback(state);

            var scaleTransform = EnsureScaleTransform(element, out _);
            StopAnimation(state);
            int version = state.Version;
            var from = Math.Max(0.01, scaleTransform.ScaleX);

            if (rebound)
            {
                StartReleaseAnimation(scaleTransform, state, version, from,
                    TimeSpan.FromMilliseconds(130), TimeSpan.FromMilliseconds(160));
            }
            else
            {
                AnimateTo(scaleTransform, state, version, from, 1.0,
                    TimeSpan.FromMilliseconds(110), null);
            }
        }

        private static void AttachRootFallback(UIElement element, PressState state)
        {
            if (state.RootReleaseTarget != null) return;
            if (element.XamlRoot?.Content is not UIElement root) return;

            PointerEventHandler releaseHandler = (_, args) =>
            {
                if (state.PointerId == 0 || args.Pointer.PointerId != state.PointerId) return;
                FinishPress(element, state, rebound: true);
            };
            PointerEventHandler cancelHandler = (_, args) =>
            {
                if (state.PointerId == 0 || args.Pointer.PointerId != state.PointerId) return;
                FinishPress(element, state, rebound: false);
            };

            state.RootReleaseTarget = root;
            state.RootReleaseHandler = releaseHandler;
            state.RootCancelHandler = cancelHandler;
            root.AddHandler(UIElement.PointerReleasedEvent, releaseHandler, handledEventsToo: true);
            root.AddHandler(UIElement.PointerCanceledEvent, cancelHandler, handledEventsToo: true);
        }

        private static void DetachRootFallback(PressState state)
        {
            if (state.RootReleaseTarget == null) return;
            if (state.RootReleaseHandler != null)
                state.RootReleaseTarget.RemoveHandler(UIElement.PointerReleasedEvent, state.RootReleaseHandler);
            if (state.RootCancelHandler != null)
                state.RootReleaseTarget.RemoveHandler(UIElement.PointerCanceledEvent, state.RootCancelHandler);
            state.RootReleaseTarget = null;
            state.RootReleaseHandler = null;
            state.RootCancelHandler = null;
        }

        private static PressState GetOrCreateState(UIElement element, out ScaleTransform scaleTransform)
        {
            scaleTransform = EnsureScaleTransform(element, out _);
            var state = _states.GetValue(element, _ => new PressState());
            state.ScaleTransform = scaleTransform;
            return state;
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

        private static void StopAnimation(PressState state)
        {
            state.Version++;
            if (state.Animation != null)
            {
                state.Animation.Stop();
                state.Animation = null;
            }
        }

        private static Storyboard AnimateTo(ScaleTransform scaleTransform, PressState state,
            int version, double from, double to, TimeSpan duration, Action? completed)
        {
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
                if (version != state.Version) return;
                scaleTransform.ScaleX = to;
                scaleTransform.ScaleY = to;
                if (ReferenceEquals(state.Animation, sb))
                    state.Animation = null;
                completed?.Invoke();
            };
            state.Animation = sb;
            sb.Begin();
            return sb;
        }

        private static void StartReleaseAnimation(ScaleTransform scaleTransform, PressState state,
            int version, double from, TimeSpan bounce, TimeSpan back)
        {
            var total = bounce + back;
            scaleTransform.ScaleX = from;
            scaleTransform.ScaleY = from;

            var sx = new DoubleAnimationUsingKeyFrames { Duration = total };
            var sy = new DoubleAnimationUsingKeyFrames { Duration = total };
            foreach (var animation in new[] { sx, sy })
            {
                animation.KeyFrames.Add(new EasingDoubleKeyFrame
                {
                    KeyTime = KeyTime.FromTimeSpan(TimeSpan.Zero),
                    Value = from
                });
                animation.KeyFrames.Add(new EasingDoubleKeyFrame
                {
                    KeyTime = KeyTime.FromTimeSpan(bounce),
                    Value = 1.07,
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
                if (version != state.Version) return;
                scaleTransform.ScaleX = 1.0;
                scaleTransform.ScaleY = 1.0;
                if (ReferenceEquals(state.Animation, storyboard))
                    state.Animation = null;
            };
            state.Animation = storyboard;
            storyboard.Begin();
        }

        private static void PlayBounceCore(ScaleTransform scaleTransform, PressState state,
            int version, double start, double peak, double end,
            int pressMs, int bounceMs, int settleMs)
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
                if (version != state.Version) return;
                scaleTransform.ScaleX = end;
                scaleTransform.ScaleY = end;
                if (ReferenceEquals(state.Animation, sb))
                    state.Animation = null;
            };
            state.Animation = sb;
            sb.Begin();
        }

        private sealed class PressState
        {
            public bool IsPressed { get; set; }
            public Storyboard? Animation { get; set; }
            public int Version { get; set; }
            public uint PointerId { get; set; }
            public bool HasCapture { get; set; }
            public ScaleTransform? ScaleTransform { get; set; }
            public UIElement? RootReleaseTarget { get; set; }
            public PointerEventHandler? RootReleaseHandler { get; set; }
            public PointerEventHandler? RootCancelHandler { get; set; }
        }
    }
}
