using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace Marcusvieira88.GameAds.Internal
{
    internal sealed class HttpRequest
    {
        public string Method = "GET";
        public string Url;
        public string Body;
        public int TimeoutSec = 15;
        public readonly Dictionary<string, string> Headers = new Dictionary<string, string>();

        public override string ToString() => $"{Method} {Url}";
    }

    internal sealed class HttpResponse
    {
        /// <summary>HTTP status, or 0 when the request never reached the server (offline, DNS, refused, timeout).</summary>
        public long Status;
        public string Body;
        public string Error;

        public bool Ok => Status >= 200 && Status < 300;
        public bool IsNetworkError => Status == 0;
        public bool IsRetryable => Status == 0 || Status == 408 || Status == 429 || Status >= 500;

        public static HttpResponse NetworkError(string error) => new HttpResponse { Status = 0, Error = error };
    }

    /// <summary>
    /// The only place that talks to the network. Production uses UnityWebRequest; unit tests use a fake,
    /// so every flow above this layer is testable without a server.
    /// Callbacks are always invoked on the Unity main thread.
    /// </summary>
    internal interface ITransport
    {
        void Send(HttpRequest request, Action<HttpResponse> done);

        /// <summary>Downloads an image. Exactly one of texture/error is non-null.</summary>
        void DownloadTexture(string url, Action<Texture2D, string> done);
    }

    internal sealed class UnityWebRequestTransport : ITransport
    {
        private readonly MonoBehaviour host;

        public UnityWebRequestTransport(MonoBehaviour host) => this.host = host;

        public void Send(HttpRequest request, Action<HttpResponse> done) => host.StartCoroutine(SendRoutine(request, done));

        public void DownloadTexture(string url, Action<Texture2D, string> done) => host.StartCoroutine(TextureRoutine(url, done));

        private static IEnumerator SendRoutine(HttpRequest request, Action<HttpResponse> done)
        {
            using (var uwr = new UnityWebRequest(request.Url, request.Method))
            {
                uwr.downloadHandler = new DownloadHandlerBuffer();
                if (request.Body != null)
                {
                    uwr.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(request.Body));
                    uwr.SetRequestHeader("Content-Type", "application/json");
                }
                foreach (var h in request.Headers) uwr.SetRequestHeader(h.Key, h.Value);
                uwr.timeout = request.TimeoutSec;

                yield return uwr.SendWebRequest();

                HttpResponse response;
                if (uwr.result == UnityWebRequest.Result.ConnectionError ||
                    uwr.result == UnityWebRequest.Result.DataProcessingError)
                    response = HttpResponse.NetworkError(uwr.error);
                else
                    response = new HttpResponse { Status = uwr.responseCode, Body = uwr.downloadHandler.text, Error = uwr.error };

                done(response);
            }
        }

        private static IEnumerator TextureRoutine(string url, Action<Texture2D, string> done)
        {
            using (var uwr = UnityWebRequestTexture.GetTexture(url, true))
            {
                uwr.timeout = 20;
                yield return uwr.SendWebRequest();
                if (uwr.result != UnityWebRequest.Result.Success)
                {
                    done(null, $"{uwr.error} ({url})");
                    yield break;
                }
                var texture = DownloadHandlerTexture.GetContent(uwr);
                texture.name = "GameSdkCreative";
                texture.wrapMode = TextureWrapMode.Clamp;
                done(texture, null);
            }
        }
    }
}
