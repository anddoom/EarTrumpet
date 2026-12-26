using EarTrumpet.DataModel.Browser;
using EarTrumpet.UI.Helpers;
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace EarTrumpet.UI.ViewModels
{
    public class BrowserTabViewModel : BindableBase
    {
        private const int VolumeThrottleMs = 40;
        private static readonly ConcurrentDictionary<string, ImageSource> s_favIconCache =
            new ConcurrentDictionary<string, ImageSource>(StringComparer.Ordinal);

        public string InstanceId { get; }
        public string Browser { get; private set; }
        public int TabId { get; }

        public string Title { get; private set; }
        public string Url { get; private set; }
        public string FavIconUrl { get; private set; }
        public ImageSource FavIcon { get; private set; }
        public char IconText => string.IsNullOrWhiteSpace(Title) ? '?' : Title.ToUpperInvariant().FirstOrDefault(char.IsLetterOrDigit);

        public string SinkLabel { get; private set; }
        public bool HasCustomSink => !string.IsNullOrWhiteSpace(SinkLabel);
        public string SinkStatus { get; private set; }
        public string SinkStatusMessage { get; private set; }
        public bool HasSinkNotice => !string.IsNullOrWhiteSpace(SinkStatusMessage);
        public bool HasSinkError => SinkStatus == "error" || SinkStatus == "partial";
        public bool NeedsSinkPermission => SinkStatus == "needs_permission";
        public string SinkStatusGlyph =>
            SinkStatus == "needs_permission" ? "\xE8D7" :
            SinkStatus == "error" || SinkStatus == "partial" ? "\xE7BA" :
            SinkStatus == "ok" ? "\xE73E" : "\xE7F5";

        public string ToolTipText
        {
            get
            {
                var lines = Title ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(SinkLabel))
                {
                    lines += $"\nSaída: {SinkLabel}";
                }
                if (!string.IsNullOrWhiteSpace(SinkStatusMessage))
                {
                    lines += $"\n{SinkStatusMessage}";
                }
                return lines;
            }
        }

        public bool IsMuted
        {
            get => _isMuted;
            set
            {
                if (_isMuted != value)
                {
                    _isMuted = value;
                    RaisePropertyChanged(nameof(IsMuted));
                    BrowserTabBridgeService.Current.SetTabMuted(InstanceId, TabId, _isMuted);
                }
            }
        }

        public int Volume
        {
            get => _volume;
            set
            {
                var clamped = Math.Max(0, Math.Min(100, value));
                if (_volume != clamped)
                {
                    _volume = clamped;
                    RaisePropertyChanged(nameof(Volume));
                    ScheduleVolumeSend(_volume);
                }
            }
        }

        public ICommand ToggleMute { get; }
        public ICommand ResetSinkCommand { get; }

        private readonly DispatcherTimer _volumeThrottleTimer;
        private long _lastVolumeSentTicks;
        private int? _pendingVolume;
        private bool _isMuted;
        private int _volume = 100;

        public BrowserTabViewModel(BrowserTabInfo info)
        {
            InstanceId = info.InstanceId;
            Browser = info.Browser;
            TabId = info.TabId;

            _volumeThrottleTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(VolumeThrottleMs)
            };
            _volumeThrottleTimer.Tick += OnVolumeThrottleTick;

            ToggleMute = new RelayCommand(() => IsMuted = !IsMuted);
            ResetSinkCommand = new RelayCommand(ResetOutputDevice);

            UpdateFrom(info);
        }

        public void SetOutputDevice(string deviceLabel)
        {
            var normalized = string.IsNullOrWhiteSpace(deviceLabel) ? string.Empty : deviceLabel.Trim();
            SinkStatus = "pending";
            SinkStatusMessage = string.IsNullOrEmpty(normalized)
                ? "Restaurando dispositivo padrão..."
                : $"Alterando saída para {normalized}...";
            RaiseSinkPropertiesChanged();

            BrowserTabBridgeService.Current.SetTabSink(InstanceId, TabId, normalized);
        }

        public void ResetOutputDevice()
        {
            SetOutputDevice(string.Empty);
        }

        public void ApplySinkResult(BrowserSinkResultEventArgs result)
        {
            if (result == null) return;

            SinkStatus = result.Status ?? "error";
            SinkStatusMessage = result.Message ?? string.Empty;

            if (SinkStatus == "ok" || SinkStatus == "partial")
            {
                SinkLabel = result.DeviceLabel ?? string.Empty;
            }

            RaiseSinkPropertiesChanged();
        }

        private void RaiseSinkPropertiesChanged()
        {
            RaisePropertyChanged(nameof(SinkLabel));
            RaisePropertyChanged(nameof(HasCustomSink));
            RaisePropertyChanged(nameof(SinkStatus));
            RaisePropertyChanged(nameof(SinkStatusMessage));
            RaisePropertyChanged(nameof(HasSinkNotice));
            RaisePropertyChanged(nameof(HasSinkError));
            RaisePropertyChanged(nameof(NeedsSinkPermission));
            RaisePropertyChanged(nameof(SinkStatusGlyph));
            RaisePropertyChanged(nameof(ToolTipText));
        }

        public void UpdateFrom(BrowserTabInfo info)
        {
            if (info == null) return;

            Browser = info.Browser;

            if (Title != info.Title)
            {
                Title = info.Title;
                RaisePropertyChanged(nameof(Title));
                RaisePropertyChanged(nameof(IconText));
                RaisePropertyChanged(nameof(ToolTipText));
            }

            var incomingSink = info.SinkLabel ?? string.Empty;
            if ((SinkLabel ?? string.Empty) != incomingSink)
            {
                SinkLabel = incomingSink;
                RaisePropertyChanged(nameof(SinkLabel));
                RaisePropertyChanged(nameof(HasCustomSink));
                RaisePropertyChanged(nameof(ToolTipText));
            }

            if (Url != info.Url)
            {
                Url = info.Url;
                RaisePropertyChanged(nameof(Url));
            }

            if (FavIconUrl != info.FavIconUrl)
            {
                FavIconUrl = info.FavIconUrl;
                FavIcon = LoadFavIcon(FavIconUrl);
                RaisePropertyChanged(nameof(FavIconUrl));
                RaisePropertyChanged(nameof(FavIcon));
            }

            if (_isMuted != info.Muted)
            {
                _isMuted = info.Muted;
                RaisePropertyChanged(nameof(IsMuted));
            }

            // Do not overwrite slider state while a throttled user drag is pending.
            if (!_pendingVolume.HasValue)
            {
                var incomingVolume = Math.Max(0, Math.Min(100, (int)Math.Round(info.Volume * 100f)));
                if (_volume != incomingVolume)
                {
                    _volume = incomingVolume;
                    RaisePropertyChanged(nameof(Volume));
                }
            }
        }

        private void ScheduleVolumeSend(int volumePercent)
        {
            var nowTicks = DateTime.UtcNow.Ticks;
            var elapsedMs = (nowTicks - _lastVolumeSentTicks) / TimeSpan.TicksPerMillisecond;

            if (elapsedMs >= VolumeThrottleMs)
            {
                _pendingVolume = null;
                _volumeThrottleTimer.Stop();
                SendVolumeNow(volumePercent);
            }
            else
            {
                _pendingVolume = volumePercent;
                if (!_volumeThrottleTimer.IsEnabled)
                {
                    var remainingMs = Math.Max(10, VolumeThrottleMs - (int)elapsedMs);
                    _volumeThrottleTimer.Interval = TimeSpan.FromMilliseconds(remainingMs);
                    _volumeThrottleTimer.Start();
                }
            }
        }

        private void OnVolumeThrottleTick(object sender, EventArgs e)
        {
            _volumeThrottleTimer.Stop();
            if (_pendingVolume.HasValue)
            {
                var value = _pendingVolume.Value;
                _pendingVolume = null;
                SendVolumeNow(value);
            }
        }

        private void SendVolumeNow(int volumePercent)
        {
            _lastVolumeSentTicks = DateTime.UtcNow.Ticks;
            BrowserTabBridgeService.Current.SetTabVolume(InstanceId, TabId, volumePercent / 100f);
        }

        private const int MaxFavIconLength = 64 * 1024;

        private static ImageSource LoadFavIcon(string url)
        {
            if (string.IsNullOrWhiteSpace(url) || url.Length > MaxFavIconLength)
            {
                return null;
            }

            if (s_favIconCache.TryGetValue(url, out var cached))
            {
                return cached;
            }

            try
            {
                ImageSource image = null;
                if (url.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
                {
                    var commaIndex = url.IndexOf(',');
                    if (commaIndex > 0)
                    {
                        var meta = url.Substring(0, commaIndex);
                        if (meta.IndexOf(";base64", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            var bytes = Convert.FromBase64String(url.Substring(commaIndex + 1));
                            if (bytes.Length <= MaxFavIconLength)
                            {
                                var bmp = new BitmapImage();
                                using (var ms = new MemoryStream(bytes))
                                {
                                    bmp.BeginInit();
                                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                                    bmp.DecodePixelWidth = 32;
                                    bmp.StreamSource = ms;
                                    bmp.EndInit();
                                }
                                bmp.Freeze();
                                image = bmp;
                            }
                        }
                    }
                }
                else if (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.UriSource = new Uri(url, UriKind.Absolute);
                    bmp.DecodePixelWidth = 32;
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                    bmp.EndInit();
                    image = bmp;
                }

                if (image != null)
                {
                    s_favIconCache[url] = image;
                }
                return image;
            }
            catch
            {
                return null;
            }
        }
    }
}
