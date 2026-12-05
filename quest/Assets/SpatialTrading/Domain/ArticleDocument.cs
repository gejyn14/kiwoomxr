using System;
using System.Collections.Generic;

namespace SpatialTrading.Domain
{
    public enum ArticleState { Live, BodyUnavailable, Filing }

    /// <summary>One news article or filing as served by the gateway; the body is plain paragraphs.</summary>
    public sealed class ArticleDocument
    {
        public string Id { get; }
        public bool IsFiling { get; }
        public string Source { get; }
        public string Title { get; }
        public DateTimeOffset PublishedAt { get; }
        public string Url { get; }
        public string FilingType { get; }
        public IReadOnlyList<string> Paragraphs { get; }
        public ArticleState State { get; }

        public ArticleDocument(string id, bool isFiling, string source, string title, DateTimeOffset publishedAt,
            string url, string filingType, IReadOnlyList<string> paragraphs, ArticleState state)
        {
            if (string.IsNullOrEmpty(id) || source == null || string.IsNullOrWhiteSpace(title) || string.IsNullOrEmpty(url) || paragraphs == null)
                throw new ArgumentException("Article requires id, source, title, url and paragraphs.");
            Id = id; IsFiling = isFiling; Source = source; Title = title; PublishedAt = publishedAt; Url = url;
            FilingType = filingType; Paragraphs = new List<string>(paragraphs).AsReadOnly(); State = state;
        }
    }

    /// <summary>Ticket counter so a late reply for a superseded request can be ignored.</summary>
    public sealed class LatestRequest
    {
        int _latest;
        public int Next() => ++_latest;
        public bool IsCurrent(int ticket) => ticket == _latest;
    }
}
