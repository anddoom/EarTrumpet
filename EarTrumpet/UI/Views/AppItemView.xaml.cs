using EarTrumpet.Extensions;
using EarTrumpet.UI.Helpers;
using EarTrumpet.UI.ViewModels;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;

namespace EarTrumpet.UI.Views
{
    public partial class AppItemView : UserControl
    {
        private const double DraggedOriginalOpacity = 0.35;

        private IAppItemViewModel App => (IAppItemViewModel)DataContext;
        private Point? _dragStartPoint;
        private bool _isDragging;
        private DragIconAdorner _dragAdorner;
        private UIElement _adornerScope;

        public AppItemView()
        {
            InitializeComponent();

            PreviewMouseRightButtonUp += (_, __) => OpenPopup();
            MuteButton.PreviewMouseLeftButtonDown += OnMuteButtonPreviewMouseLeftButtonDown;
            MuteButton.PreviewMouseMove += OnMuteButtonPreviewMouseMove;
            MuteButton.PreviewMouseLeftButtonUp += OnMuteButtonPreviewMouseLeftButtonUp;
            GiveFeedback += OnGiveFeedback;
            Loaded += (_, __) =>
            {
                var container = this.FindVisualParent<ListViewItem>();
                if (container != null)
                {
                    container.PreviewKeyDown += OnPreviewKeyDown;
                }
            };
        }

        private bool CanStartDrag()
        {
            if (App == null || !App.IsMovable || App.IsExpanded)
            {
                return false;
            }

            var windowContext = Window.GetWindow(this)?.DataContext;
            var flyout = windowContext as FlyoutViewModel;
            if (flyout != null)
            {
                return flyout.IsExpanded && flyout.Devices.Count > 1;
            }

            var fullWindow = windowContext as FullWindowViewModel;
            if (fullWindow != null)
            {
                return fullWindow.AllDevices.Count > 1;
            }

            return false;
        }

        private void OnMuteButtonPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _dragStartPoint = CanStartDrag() ? (Point?)e.GetPosition(this) : null;
        }

        private void OnMuteButtonPreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (_isDragging || !_dragStartPoint.HasValue || e.LeftButton != MouseButtonState.Pressed)
            {
                return;
            }

            var currentPosition = e.GetPosition(this);
            var diff = _dragStartPoint.Value - currentPosition;

            if (Math.Abs(diff.X) >= SystemParameters.MinimumHorizontalDragDistance ||
                Math.Abs(diff.Y) >= SystemParameters.MinimumVerticalDragDistance)
            {
                _dragStartPoint = null;

                if (!CanStartDrag())
                {
                    return;
                }

                StartDrag();
            }
        }

        private void StartDrag()
        {
            _isDragging = true;
            var window = Window.GetWindow(this);
            _adornerScope = window?.Content as UIElement ?? this;
            var adornerLayer = AdornerLayer.GetAdornerLayer(_adornerScope);
            DragEventHandler dragOverHandler = (_, __) => UpdateDragAdornerPosition();

            try
            {
                // Release capture so MuteButton does not trigger a mute click when dragging from the icon.
                Mouse.Capture(null);

                if (adornerLayer != null && AppIconContainer.ActualWidth > 0 && AppIconContainer.ActualHeight > 0)
                {
                    _dragAdorner = new DragIconAdorner(_adornerScope, AppIconContainer);
                    UpdateDragAdornerPosition();
                    adornerLayer.Add(_dragAdorner);
                    _dragAdorner.PlayEntranceAnimation();
                }

                IconHost.Opacity = DraggedOriginalOpacity;

                if (window != null)
                {
                    window.AddHandler(DragDrop.PreviewDragOverEvent, dragOverHandler, true);
                }

                var data = new DataObject(typeof(IAppItemViewModel), App);
                DragDrop.DoDragDrop(this, data, DragDropEffects.Move);
            }
            finally
            {
                DeviceView.ClearAllDragHighlights();

                if (window != null)
                {
                    window.RemoveHandler(DragDrop.PreviewDragOverEvent, dragOverHandler);
                }

                IconHost.ClearValue(OpacityProperty);

                if (adornerLayer != null && _dragAdorner != null)
                {
                    adornerLayer.Remove(_dragAdorner);
                }

                _dragAdorner = null;
                _adornerScope = null;
                _isDragging = false;
            }
        }

        private void OnGiveFeedback(object sender, GiveFeedbackEventArgs e)
        {
            UpdateDragAdornerPosition();
        }

        private void UpdateDragAdornerPosition()
        {
            if (_dragAdorner == null || _adornerScope == null)
            {
                return;
            }

            try
            {
                var screenPos = System.Windows.Forms.Control.MousePosition;
                var relativePos = _adornerScope.PointFromScreen(new Point(screenPos.X, screenPos.Y));
                _dragAdorner.UpdatePosition(relativePos);
            }
            catch (InvalidOperationException)
            {
                // Element is no longer connected to a presentation source.
            }
        }

        private void OnMuteButtonPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            _dragStartPoint = null;
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.M:
                case Key.OemPeriod:
                    App.IsMuted = !App.IsMuted;
                    e.Handled = true;
                    break;
                case Key.Right:
                case Key.OemPlus:
                    App.Volume++;
                    e.Handled = true;
                    break;
                case Key.Left:
                case Key.OemMinus:
                    App.Volume--;
                    e.Handled = true;
                    break;
                case Key.Space:
                    OpenPopup();
                    e.Handled = true;
                    break;
            }
        }

        private void OpenPopup()
        {
            var viewModel = Window.GetWindow(this).DataContext as IPopupHostViewModel;
            if (viewModel != null && App != null && !App.IsExpanded)
            {
                viewModel.OpenPopup(App, this);
            }
        }
    }
}
