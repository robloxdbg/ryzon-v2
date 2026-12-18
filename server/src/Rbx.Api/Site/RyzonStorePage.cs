using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Rbx.Api.Site;

             
                                                              
                                                                                  
                                                                                 
                                                                        
              
public static partial class RyzonStorePage
{
    [GeneratedRegex("data-buy-robux-page=\"([^\"]*)\"")]
    private static partial Regex DataAttribute();

    public static string Rewrite(string html, bool enabled, string? giftingOrigin = null)
    {
        if (!enabled) return html;

        var match = DataAttribute().Match(html);
        if (!match.Success) return html;

        var root = JsonNode.Parse(WebUtility.HtmlDecode(match.Groups[1].Value));
        if (root?["sections"] is not JsonArray sections) return html;

        foreach (var node in sections)
        {
            if (node is not JsonObject section) continue;

            switch (section["sectionType"]?.GetValue<string>())
            {
                case "PAYMENTS_PRODUCT_SECTION_TYPE_PRODUCTS_LIST":                                                                                 
                    section["products"] = new JsonArray();
                    break;
                case "PAYMENTS_PRODUCT_SECTION_TYPE_SUBSCRIPTION_V2":
                    DropPlusTiers(section);
                    break;
            }
        }

        // Roblox's "Request Robux" section (PAYMENTS_PRODUCT_SECTION_TYPE_ROBUX_GIFT, as on the live Buy Robux page): its
        // modal shares the account's own /gift-robux link, where friends send Robux from their balance (GiftingController).
        if (giftingOrigin is not null && !sections.Any(x => x?["robuxGift"] is not null))
            sections.Add(new JsonObject
            {
                ["sectionHeaderTranslationKey"] = "Feature.BuyRobux.Heading.MoreWays",
                ["products"] = new JsonArray(),
                ["robuxGift"] = new JsonObject
                {
                    ["giftingUrl"] = giftingOrigin + "/gift-robux?user=[[RBX:USERID]]",
                    ["titleTranslationKey"] = "Feature.BuyRobux.Heading.RobuxGiftSection",
                    ["bodyTranslationKey"] = "Feature.BuyRobux.Description.RobuxGiftSection",
                    ["buttonTextTranslationKey"] = "Feature.BuyRobux.Action.Request",
                },
                ["showExpand"] = false,
                ["sectionType"] = "PAYMENTS_PRODUCT_SECTION_TYPE_ROBUX_GIFT",
                ["sectionDisplayState"] = "SECTION_DISPLAY_STATE_DEFAULT",
                ["showPersonalizedRecommendationsMenu"] = false,
            });

        return html.Substring(0, match.Index)
            + "data-buy-robux-page=\""
            + WebUtility.HtmlEncode(root.ToJsonString())
            + "\""
            + html.Substring(match.Index + match.Length);
    }

                                                                                                       
    static readonly HashSet<string> RetiredPlusTiers = ["5393860095836815561", "7014010777380192425"];

    static void DropPlusTiers(JsonObject section)
    {
        if (section["subscriptionV2"]?["products"] is not JsonArray tiers) return;

        for (var i = tiers.Count - 1; i >= 0; i--)
            if (tiers[i]?["subscriptionProductId"]?.GetValue<string>() is { } id && RetiredPlusTiers.Contains(id))
                tiers.RemoveAt(i);
    }
}
