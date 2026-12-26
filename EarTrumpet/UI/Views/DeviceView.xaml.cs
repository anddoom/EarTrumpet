using EarTrumpet.UI.Helpers;
using EarTrumpet.UI.ViewModels;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;

namespace EarTrumpet.UI.Views
{
    public partial class DeviceView : UserControl
    {
        public static string DeviceListItemKey = "DeviceListItem";
        private static DeviceView s_activeDropTarget;

        public DeviceViewModel Device { get { return (DeviceViewModel)GetValue(DeviceProperty); } set { SetValue(DeviceProperty, value); } }
        public static readonly DependencyProperty DeviceProperty =
            DependencyProperty.Register("Device", typeof(DeviceViewModel), typeof(DeviceView), new PropertyMetadata(new PropertyChangedCallback(DeviceChanged)));

        public bool IsDisplayNameVisible { get { return (bool)GetValue(IsDisplayNameVisibleProperty); } set { SetValue(IsDisplayNameVisibleProperty, value); } }
        public static readonly DependencyProperty IsDisplayNameVisibleProperty =
            DependencyProperty.Register("IsDisplayNameVisible", typeof(bool), typeof(DeviceView), new PropertyMetadata(true));

        public bool IsAppListVisible { get { return (bool)GetValue(IsAppListVisibleProperty); } set { SetValue(IsAppListVisibleProperty, value); } }
        public static readonly DependencyProperty IsAppListVisibleProperty =
            DependencyProperty.Register("IsAppListVisible", typeof(bool), typeof(DeviceView), new PropertyMetadata(true));

        public bool IsDragOver { get { return (bool)GetValue(IsDragOverProperty); } set { SetValue(IsDragOverProperty, value); } }
        public static readonly DependencyProperty IsDragOverProperty =
            DependencyProperty.Register("IsDragOver", typeof(bool), typeof(DeviceView), new PropertyMetadata(false));

        public DeviceView()
        {
            InitializeComponent();

            DeviceListItem.PreviewKeyDown += OnPreviewKeyDown;
            DeviceListItem.PreviewMouseRightButtonUp += (_, __) => OpenPopup();
            Unloaded += (_, __) => ClearDropHighlight(this);
            IsVisibleChanged += (_, e) =>
            {
                if (e.NewValue is bool visible && !visible)
                {
                    ClearDropHighlight(this);
                }
            };
        }

        internal static void ClearAllDragHighlights()
        {
            if (s_activeDropTarget != null)
            {
                s_activeDropTarget.IsDragOver = false;
                s_activeDropTarget = null;
            }
        }

        private static void SetActiveDropTarget(DeviceView target)
        {
            if (ReferenceEquals(s_activeDropTarget, target))
            {
                if (target != null && !target.IsDragOver)
                {
                    target.IsDragOver = true;
                }
                return;
            }

            if (s_activeDropTarget != null)
            {
                s_activeDropTarget.IsDragOver = false;
            }

            s_activeDropTarget = target;
            if (s_activeDropTarget != null)
            {
                s_activeDropTarget.IsDragOver = true;
            }
        }

        private static void ClearDropHighlight(DeviceView target)
        {
            if (target == null) return;
            target.IsDragOver = false;
            if (ReferenceEquals(s_activeDropTarget, target))
            {
                s_activeDropTarget = null;
            }
        }

        public void FocusAndRemoveFocusVisual()
        {
            DeviceListItem.Focus();
            RemoveFocusVisual(DeviceListItem);
        }

        private void RemoveFocusVisual(UIElement element)
        {
            var adornerLayer = AdornerLayer.GetAdornerLayer(element);
            var adorners = adornerLayer.GetAdorners(element);
            if (adorners != null)
            {
                foreach (var adorner in adorners)
                {
                    adornerLayer.Remove(adorner);
                }
            }
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.M:
                case Key.OemPeriod:
                    Device.IsMuted = !Device.IsMuted;
                    e.Handled = true;
                    break;
                case Key.Right:
                case Key.OemPlus:
                    Device.Volume++;
                    e.Handled = true;
                    break;
                case Key.Left:
                case Key.OemMinus:
                    Device.Volume--;
                    e.Handled = true;
                    break;
                case Key.Space:
                    OpenPopup();
                    e.Handled = true;
                    break;
            }
        }

        private static void DeviceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var self = (DeviceView)d;
            self.GridRoot.DataContext = self;
        }

        private void TouchSlider_TouchUp(object sender, TouchEventArgs e)
        {
            SystemSoundsHelper.PlayBeepSound.Execute(null);
        }

        private void TouchSlider_MouseUp(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left)
            {
                SystemSoundsHelper.PlayBeepSound.Execute(null);
            }
        }

        private void OpenPopup()
        {
            var viewModel = Window.GetWindow(DeviceListItem).DataContext as IPopupHostViewModel;
            if (viewModel != null)
            {
                viewModel.OpenPopup(Device, DeviceListItem);
            }
        }

        private static IAppItemViewModel GetDraggedApp(DragEventArgs e)
        {
            if (e.Data.GetDataPresent(typeof(IAppItemViewModel)))
            {
                return e.Data.GetData(typeof(IAppItemViewModel)) as IAppItemViewModel;
            }
            return null;
        }

        private static BrowserTabViewModel GetDraggedTab(DragEventArgs e)
        {
            if (e.Data.GetDataPresent(typeof(BrowserTabViewModel)))
            {
                return e.Data.GetData(typeof(BrowserTabViewModel)) as BrowserTabViewModel;
            }
            return null;
        }

        private bool CanDropApp(IAppItemViewModel app)
        {
            return app != null && app.IsMovable && Device != null && !Device.Apps.Contains(app);
        }

        private bool CanDropTab(BrowserTabViewModel tab)
        {
            return tab != null && Device != null && !string.IsNullOrWhiteSpace(Device.DisplayName);
        }

        private void OnDragEnterOrOver(object sender, DragEventArgs e)
        {
            var app = GetDraggedApp(e);
            var tab = app == null ? GetDraggedTab(e) : null;

            if (CanDropApp(app) || CanDropTab(tab))
            {
                e.Effects = DragDropEffects.Move;
                SetActiveDropTarget(this);
            }
            else
            {
                e.Effects = DragDropEffects.None;
                ClearDropHighlight(this);
            }
            e.Handled = true;
        }

        private void OnDragLeave(object sender, DragEventArgs e)
        {
            var pos = e.GetPosition(GridRoot);
            // Strict interior check so crossing the shared pixel edge between stacked devices always clears.
            var isStrictlyInside =
                pos.X > 1 && pos.Y > 1 &&
                pos.X < GridRoot.ActualWidth - 1 &&
                pos.Y < GridRoot.ActualHeight - 1;

            if (!isStrictlyInside)
            {
                ClearDropHighlight(this);
            }
        }

        private void OnDrop(object sender, DragEventArgs e)
        {
            ClearAllDragHighlights();

            var app = GetDraggedApp(e);
            if (CanDropApp(app))
            {
                Device.MoveAppToThisDevice(app);
                e.Handled = true;
                return;
            }

            var tab = GetDraggedTab(e);
            if (CanDropTab(tab))
            {
                tab.SetOutputDevice(Device.DisplayName);
                e.Handled = true;
            }
        }
    }
}
