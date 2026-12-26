using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace EarTrumpet.UI.Helpers
{
    public sealed class DragIconAdorner : Adorner
    {
        private readonly Border _child;
        private readonly ScaleTransform _scaleTransform;
        private readonly double _width;
        private readonly double _height;
        private double _leftOffset;
        private double _topOffset;

        public DragIconAdorner(UIElement adornedElement, FrameworkElement source) : base(adornedElement)
        {
            IsHitTestVisible = false;
            UseLayoutRounding = true;

            _width = source.ActualWidth;
            _height = source.ActualHeight;
            _scaleTransform = new ScaleTransform(1.0, 1.0, _width / 2.0, _height / 2.0);

            _child = new Border
            {
                Width = _width,
                Height = _height,
                Opacity = 0.85,
                RenderTransform = _scaleTransform,
                Background = new VisualBrush(source)
                {
                    Stretch = Stretch.Uniform
                },
                Effect = new DropShadowEffect
                {
                    BlurRadius = 8,
                    ShadowDepth = 2,
                    Opacity = 0.35,
                    Color = Colors.Black
                }
            };

            AddVisualChild(_child);
        }

        public void PlayEntranceAnimation()
        {
            if (Themes.Manager.Current.AnimationsEnabled)
            {
                var easing = new QuadraticEase { EasingMode = EasingMode.EaseOut };
                var scaleAnim = new DoubleAnimation(1.0, 1.15, TimeSpan.FromMilliseconds(100))
                {
                    EasingFunction = easing
                };
                var opacityAnim = new DoubleAnimation(0.55, 0.85, TimeSpan.FromMilliseconds(80));

                _scaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
                _scaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);
                _child.BeginAnimation(OpacityProperty, opacityAnim);
            }
            else
            {
                _scaleTransform.ScaleX = 1.1;
                _scaleTransform.ScaleY = 1.1;
                _child.Opacity = 0.85;
            }
        }

        public void UpdatePosition(Point position)
        {
            _leftOffset = position.X - (_width / 2.0);
            _topOffset = position.Y - (_height / 2.0);

            var layer = Parent as AdornerLayer;
            layer?.Update(AdornedElement);
        }

        protected override int VisualChildrenCount => 1;

        protected override Visual GetVisualChild(int index) => _child;

        protected override Size MeasureOverride(Size constraint)
        {
            _child.Measure(constraint);
            return _child.DesiredSize;
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            _child.Arrange(new Rect(0, 0, _width, _height));
            return new Size(_width, _height);
        }

        public override GeneralTransform GetDesiredTransform(GeneralTransform transform)
        {
            var result = new GeneralTransformGroup();
            result.Children.Add(base.GetDesiredTransform(transform));
            result.Children.Add(new TranslateTransform(_leftOffset, _topOffset));
            return result;
        }
    }
}
