using System;
using System.Collections;
using SpatialTrading.Domain;
using UnityEngine;
using UnityEngine.Networking;

namespace SpatialTrading.Market
{
    /// <summary>
    /// One article request to the gateway (<c>GET …/v1/news/{id}/article</c>) with the pairing token header. A 200 reply is
    /// decoded with <see cref="GatewayContract.Article"/>; any other outcome, including a request that throws before it is sent
    /// or a reply that does not decode, calls <c>failed</c>. Never logs the address or the token.
    /// </summary>
    public static class ArticleClient
    {
        public const int TimeoutSeconds = 6;
        public const string TokenHeader = "X-Pairing-Token";

        public static IEnumerator Fetch(Uri uri, string token, Action<ArticleDocument> done, Action failed)
        {
            // Building or sending can throw at once (e.g. Android refuses an http:// address); that is a failure too, so
            // the panel never stays on "loading".
            UnityWebRequest request = null;
            UnityWebRequestAsyncOperation sending;
            try
            {
                request = UnityWebRequest.Get(uri);
                request.timeout = TimeoutSeconds;
                request.SetRequestHeader(TokenHeader, token ?? string.Empty);
                sending = request.SendWebRequest();
            }
            catch (Exception error)
            {
                request?.Dispose();
                Debug.LogWarning("[ArticleClient] Article request not sent: " + error.GetType().Name);
                failed?.Invoke();
                yield break;
            }
            using (request)
            {
                yield return sending;
                if (request.result != UnityWebRequest.Result.Success || request.responseCode != 200)
                {
                    Debug.LogWarning("[ArticleClient] Article request failed: " + request.result + " " + request.responseCode);
                    failed?.Invoke();
                    yield break;
                }
                ArticleDocument doc;
                try { doc = GatewayContract.Article(request.downloadHandler.text); }
                catch (Exception error)
                {
                    Debug.LogWarning("[ArticleClient] Article reply rejected: " + error.GetType().Name);
                    failed?.Invoke();
                    yield break;
                }
                done?.Invoke(doc);
            }
        }
    }
}
