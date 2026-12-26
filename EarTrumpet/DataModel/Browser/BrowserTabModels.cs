using Newtonsoft.Json;
using System.Collections.Generic;

namespace EarTrumpet.DataModel.Browser
{
    public class BrowserTabInfo
    {
        [JsonProperty("id")]
        public int TabId { get; set; }

        [JsonProperty("title")]
        public string Title { get; set; }

        [JsonProperty("url")]
        public string Url { get; set; }

        [JsonProperty("favIconUrl")]
        public string FavIconUrl { get; set; }

        [JsonProperty("audible")]
        public bool Audible { get; set; }

        [JsonProperty("muted")]
        public bool Muted { get; set; }

        [JsonProperty("volume")]
        public float Volume { get; set; } = 1.0f;

        [JsonProperty("sinkLabel")]
        public string SinkLabel { get; set; }

        [JsonIgnore]
        public string InstanceId { get; set; }

        [JsonIgnore]
        public string Browser { get; set; }
    }

    public class BrowserSinkResultEventArgs : System.EventArgs
    {
        public string InstanceId { get; set; }
        public int TabId { get; set; }
        public string Status { get; set; }
        public string DeviceLabel { get; set; }
        public string Message { get; set; }
    }

    internal class BrowserBridgeMessage
    {
        [JsonProperty("type")]
        public string Type { get; set; }

        [JsonProperty("browser")]
        public string Browser { get; set; }

        [JsonProperty("instanceId")]
        public string InstanceId { get; set; }

        [JsonProperty("version")]
        public int Version { get; set; }

        [JsonProperty("tabs")]
        public List<BrowserTabInfo> Tabs { get; set; }

        [JsonProperty("tabId")]
        public int? TabId { get; set; }

        [JsonProperty("muted")]
        public bool? Muted { get; set; }

        [JsonProperty("volume")]
        public float? Volume { get; set; }

        [JsonProperty("status")]
        public string Status { get; set; }

        [JsonProperty("deviceLabel")]
        public string DeviceLabel { get; set; }

        [JsonProperty("message")]
        public string Message { get; set; }
    }
}
