using System;
using System.Collections.Generic;

namespace Marcusvieira88.GameAds.Internal
{
    /// <summary>
    /// Typed wrapper around the REST API. Knows URLs, headers and auth, but not business rules.
    /// A 401 on a session call triggers one silent re-authentication and retry.
    /// </summary>
    internal sealed class ApiClient
    {
        private readonly ITransport transport;
        private readonly SdkLogger log;

        public ApiClient(ITransport transport, SdkLogger log)
        {
            this.transport = transport;
            this.log = log;
        }

        public string BaseUrl { get; set; }
        public string AppKey { get; set; }
        public string SessionToken { get; set; }
        public bool HasSession => !string.IsNullOrEmpty(SessionToken);

        /// <summary>Called when the session expired mid-flight. Invoke the callback with true once a new token is set.</summary>
        public Action<Action<bool>> Reauthenticate { get; set; }

        public void Init(Dictionary<string, object> body, Action<HttpResponse> done)
        {
            var request = Build("POST", "/v1/init", body);
            request.Headers["X-App-Key"] = AppKey;
            transport.Send(request, done);
        }

        public void GetAd(AdPlacement placement, Action<HttpResponse> done) =>
            Authed("GET", "/v1/ads?placement=" + PlacementName(placement), null, done);

        public void PostEvents(IList<Dictionary<string, object>> events, Action<HttpResponse> done) =>
            Authed("POST", "/v1/events", new Dictionary<string, object> { ["events"] = events }, done);

        public void ClaimReward(string impressionId, Action<HttpResponse> done) =>
            Authed("POST", "/v1/rewards/claim", new Dictionary<string, object> { ["impressionId"] = impressionId }, done);

        public void GetOffers(Action<HttpResponse> done) => Authed("GET", "/v1/offers", null, done);

        public void StartOffer(string offerId, Action<HttpResponse> done) =>
            Authed("POST", "/v1/offers/" + Uri.EscapeDataString(offerId) + "/start", new Dictionary<string, object>(), done);

        public void PendingRewards(Action<HttpResponse> done) => Authed("GET", "/v1/rewards/pending", null, done);

        public void AcknowledgeRewards(IList<string> grantIds, Action<HttpResponse> done) =>
            Authed("POST", "/v1/rewards/ack", new Dictionary<string, object> { ["grantIds"] = grantIds }, done);

        public static string PlacementName(AdPlacement placement)
        {
            switch (placement)
            {
                case AdPlacement.Banner: return "banner";
                case AdPlacement.Interstitial: return "interstitial";
                default: return "rewarded";
            }
        }

        private void Authed(string method, string path, object body, Action<HttpResponse> done, bool isRetry = false)
        {
            var request = Build(method, path, body);
            request.Headers["Authorization"] = "Bearer " + SessionToken;
            transport.Send(request, response =>
            {
                if (response.Status == 401 && !isRetry && Reauthenticate != null)
                {
                    log.Verbose($"Session rejected on {method} {path}; refreshing it");
                    Reauthenticate(ok =>
                    {
                        if (ok) Authed(method, path, body, done, true);
                        else done(response);
                    });
                    return;
                }
                done(response);
            });
        }

        private HttpRequest Build(string method, string path, object body)
        {
            var request = new HttpRequest
            {
                Method = method,
                Url = BaseUrl + path,
                Body = body == null ? null : Json.Serialize(body),
            };
            request.Headers["Accept"] = "application/json";
            request.Headers["X-Sdk-Version"] = SdkCore.Version;
            return request;
        }
    }
}
