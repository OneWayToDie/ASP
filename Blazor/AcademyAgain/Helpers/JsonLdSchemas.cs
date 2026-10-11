using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AcademyAgain.Helpers
{
    public static class JsonLdSchemas
    {
        private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        public static string Organization(string name, string url, string logoUrl)
        {
            var obj = new Dictionary<string, object?>
            {
                ["@context"] = "https://schema.org",
                ["@type"] = "Organization",
                ["name"] = name,
                ["url"] = url,
                ["logo"] = logoUrl
            };
            return JsonSerializer.Serialize(obj, Options);
        }

        public static string NewsArticle(string headline, string url, DateTime? datePublished, DateTime? dateModified, string? description, string? imageUrl)
        {
            var obj = new Dictionary<string, object?>
            {
                ["@context"] = "https://schema.org",
                ["@type"] = "NewsArticle",
                ["headline"] = headline,
                ["url"] = url
            };
            if (datePublished.HasValue)
            {
                obj["datePublished"] = datePublished.Value.ToString("yyyy-MM-ddTHH:mm:ss'Z'");
            }
            if (dateModified.HasValue)
            {
                obj["dateModified"] = dateModified.Value.ToString("yyyy-MM-ddTHH:mm:ss'Z'");
            }
            if (!string.IsNullOrWhiteSpace(description))
            {
                obj["description"] = description;
            }
            if (!string.IsNullOrWhiteSpace(imageUrl))
            {
                obj["image"] = imageUrl;
            }
            return JsonSerializer.Serialize(obj, Options);
        }

        public static string JobPosting(string title, string url, DateTime? datePosted, string? hiringOrganizationName)
        {
            var obj = new Dictionary<string, object?>
            {
                ["@context"] = "https://schema.org",
                ["@type"] = "JobPosting",
                ["title"] = title,
                ["url"] = url
            };
            if (datePosted.HasValue)
            {
                obj["datePosted"] = datePosted.Value.ToString("yyyy-MM-dd");
            }
            if (!string.IsNullOrWhiteSpace(hiringOrganizationName))
            {
                obj["hiringOrganization"] = new Dictionary<string, object?>
                {
                    ["@type"] = "Organization",
                    ["name"] = hiringOrganizationName
                };
            }
            return JsonSerializer.Serialize(obj, Options);
        }
    }
}
