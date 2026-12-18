namespace Rbx.Api.Site;

             
                                                                                               
                                                                                            
                                                                                     
              
public static class ChromeTrim
{
    // § matches any minified identifier, so these survive Roblox renaming them between Navigation bundle builds.
    static System.Text.RegularExpressions.Regex Minified(string template) =>
        new(System.Text.RegularExpressions.Regex.Escape(template).Replace("§", @"[\w$]+"), System.Text.RegularExpressions.RegexOptions.Compiled);

    static readonly System.Text.RegularExpressions.Regex NavBlock = Minified("blog:{url:(0,§.getAbsoluteUrl)(\"https://blog.roblox.com\"),idSelector:\"nav-blog\",iconClass:\"icon-nav-blog\",name:\"newsroom\",labelTranslationKey:\"Label.Newsroom\",blankTarget:!0},shop:{isModal:!0,idSelector:\"nav-shop\",iconClass:\"icon-nav-shop\",name:\"shop\",labelTranslationKey:\"Label.OfficialStore\"},giftcards:{url:(0,§.getAbsoluteUrl)(\"/giftcards-us\"),idSelector:\"nav-giftcards\",iconClass:\"icon-nav-giftcards\",name:\"giftcards\",labelTranslationKey:\"Label.GiftCards\"}");

    static readonly System.Text.RegularExpressions.Regex[] NavNodes =
    {
        // Newsroom, then the Official Store modal node that always follows it.
        Minified("(0,§.jsx)(§,{path:new URL(\"https://blog.roblox.com\"),isCurrentPath:!1,icon:\"icon-regular-fountain-pen-nib\",text:§(\"Label.Newsroom\")}),(0,§.jsx)(§,{}),"),
        Minified("(0,§.jsx)(§,{path:\"/giftcards-us\",isCurrentPath:/^\\/([a-z]{2}\\/)?giftcards-us(\\/|$)/.test(§),icon:\"icon-regular-gift-card\",text:§(\"Label.GiftCards\")}),"),
    };

    static readonly System.Text.RegularExpressions.Regex GiftPrice = new(
        @"\(0,([\w$]+)\.jsx\)\([\w$]+,\{amount:([\w$]+)\.amount,currencyCode:\2\.currency\.currencyCode\}\)", System.Text.RegularExpressions.RegexOptions.Compiled);

    static readonly System.Text.RegularExpressions.Regex PlanName = new(
        @"([\w$]+)=\(0,\(0,([\w$]+)\.useTranslation\)\(\)\.translate\)\(""Label\.Blackbird""\)", System.Text.RegularExpressions.RegexOptions.Compiled);

    static readonly System.Text.RegularExpressions.Regex SendTransfer = new(
        @"[\w$]+\([\w$]+\(\{direction:""send"",userid:String\(([\w$]+)\),transferorigination:""buyRobux""\}\),[\w$]+\)", System.Text.RegularExpressions.RegexOptions.Compiled);

    static readonly System.Text.RegularExpressions.Regex[] MenuItems =
    {
        Minified("quickLogin:{url:(0,§.getAbsoluteUrl)(\"/home\"),label:\"Label.sQuickLogin\",namespace:\"Common.AlertsAndOptions\"},"),
        Minified("safetySupport:{url:(0,§.getAbsoluteUrl)(\"/help-safety\"),label:\"Label.HelpAndSafety\",namespace:\"CommonUI.Features\"},"),
    };

    static readonly System.Text.RegularExpressions.Regex FooterList = new(
        "(?s)([QJ])=\\[\\{name:\"about\".*?\\{name:\"sitemap\"[^\\]]*\\]", System.Text.RegularExpressions.RegexOptions.Compiled);
    static readonly System.Text.RegularExpressions.Regex Privacy = new(
        "\\{name:\"your-privacy-choices\".*?\\}", System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.Singleline);

    const string RedeemLink = "{name:\"redeem\",path:\"/redeem\",label:\"Redeem\",target:\"_self\"},";
    static string FooterExtras => "{name:\"discord\",path:\"https://discord.gg/M2nr4J5VtQ\",label:\"Discord\",external:!0}," + RedeemLink;

    // Test sites have no Discord: none of the wording that makes the account's email its linked Discord.


                                                                                                                                      
                                                                                                                                             
    static readonly (string From, string To)[] TwoStep =
    {
        ("return null!==r&&r.IsEmailOnFile&&r.IsEmailVerified}", "return null!==r&&(!!r.IsDiscordLinked||r.IsEmailOnFile&&r.IsEmailVerified)}"),
        ("\"Label.EmailTwoStepVerificationCodes\":\"Email (Secure)\"", "\"Label.EmailTwoStepVerificationCodes\":\"Discord (Secure)\""),
        ("\"Heading.Email\":\"Email (Secure)\"", "\"Heading.Email\":\"Discord (Secure)\""),
        ("\"Label.TwoStepVerificationEmail\":\"Receive unique security codes at your specified email.\"", "\"Label.TwoStepVerificationEmail\":\"Receive unique security codes in your Discord direct messages.\""),
        ("\"Label.TwoStepPrerequisite\":\"Receive unique security codes at your specified email.\"", "\"Label.TwoStepPrerequisite\":\"Receive unique security codes in your Discord direct messages.\""),
        ("\"Description.TwoStepVerificationSecondary\":\"Receive unique security codes at your specified email.\"", "\"Description.TwoStepVerificationSecondary\":\"Receive unique security codes in your Discord direct messages.\""),
        ("\"Description.TwoStepverificationSecondaryEnabled\":\"Receive unique security codes at {email}.\"", "\"Description.TwoStepverificationSecondaryEnabled\":\"Receive unique security codes in your Discord direct messages.\""),
        ("\"Label.EmailTwoStepVerificationCodesToggledOn\":\"Your Account is Protected via Email Verification\"", "\"Label.EmailTwoStepVerificationCodesToggledOn\":\"Your Account is Protected via Discord Verification\""),
        ("\"Label.Dialog.EmailRequired\":\"Email Required\"", "\"Label.Dialog.EmailRequired\":\"Discord Required\""),
        ("\"Description.Dialog.MissingEmailTwoStepVerification\":\"You must provide and verify your email before you can enable 2 Step Verification.\"", "\"Description.Dialog.MissingEmailTwoStepVerification\":\"You must link your Discord account (Settings > Connections) before you can enable 2 Step Verification.\""),
        ("\"Description.Dialog.UnverifiedEmailTwoStepVerification\":\"You must verify your email before you can enable 2 Step Verification.\"", "\"Description.Dialog.UnverifiedEmailTwoStepVerification\":\"You must link your Discord account (Settings > Connections) before you can enable 2 Step Verification.\""),
        // The same card in Roblox's 2021 settings (the 2021 website year): worded as the 2026 one is.
        ("\"Label.EmailTwoStepVerificationCodes\":\"Email codes to confirm your identity\"", "\"Label.EmailTwoStepVerificationCodes\":\"Discord (Secure)\""),
        ("\"Label.TwoStepPrerequisite\":\"A verified email is required.\"", "\"Label.TwoStepPrerequisite\":\"Receive unique security codes in your Discord direct messages.\""),
        ("\"Description.TwoStepVerificationSecondary\":\"A verified email is required\"", "\"Description.TwoStepVerificationSecondary\":\"Receive unique security codes in your Discord direct messages.\""),
        ("\"Description.TwoStepverificationSecondaryEnabled\":\"Some actions like logging In will require you to enter an Email code. Codes will be sent to {email}\"", "\"Description.TwoStepverificationSecondaryEnabled\":\"Receive unique security codes in your Discord direct messages.\""),
        ("\"Response.Dialog.TwoStepDisableWarningEmail\":\"If you turn off 2-Step Verification with Email, a security code from your email will no longer be required for some actions like logging in. Are you sure?\"", "\"Response.Dialog.TwoStepDisableWarningEmail\":\"If you turn off 2-Step Verification with Discord, a security code from your Discord direct messages will no longer be required for some actions like logging in. Are you sure?\""),
        ("\"Response.SystemErrorSwitchingToEmail\":\"Error sending email code. Please choose alternate verification method or try again later.\"", "\"Response.SystemErrorSwitchingToEmail\":\"Error sending the Discord code. Please try again later.\""),
        // Account recovery (AccountRecovery.js): the contact method step takes the Discord username, sent as the email method.
        ("i=rh(r6(function(e){return yc.test(e)})(e),oe(function(){return{parsedContactMethod:e,contactMethodType:l$.Email}}))",
         "i=rh(r6(function(e){return/\\S/.test(e)})(e),oe(function(){return{parsedContactMethod:e.trim().replace(/^@/,\"\"),contactMethodType:l$.Email}}))"),
        // Roblox's 2-Step Verification challenge modal (login and other protected actions).
        ("\"Label.EnterEmailCode\":\"Enter the code we just sent you via email.\"", "\"Label.EnterEmailCode\":\"Enter the code we just sent you in a Discord direct message.\""),
        ("\"Label.EnterEmailCodeSanitizedEmail\":\"We want to make sure it's you. Enter the code we sent to your email:{lineBreak}{emailSanitized}.\"", "\"Label.EnterEmailCodeSanitizedEmail\":\"We want to make sure it's you. Enter the code we sent to your Discord:{lineBreak}{emailSanitized}.\""),
        ("\"Label.EnterEmailCodeSanitizedEmailU13\":\"We want to make sure it's you. Enter the code we sent to your parental recovery email:{lineBreak}{emailSanitized}.\"", "\"Label.EnterEmailCodeSanitizedEmailU13\":\"We want to make sure it's you. Enter the code we sent to your Discord:{lineBreak}{emailSanitized}.\""),
        ("\"Label.EmailMediaType\":\"Email\"", "\"Label.EmailMediaType\":\"Discord\""),
        ("\"Label.RobloxSupport\":\"Roblox Support\"", "\"Label.RobloxSupport\":\"Ryzon Support\""),
        ("Don't share your security codes with anyone. Roblox will never ask you for your codes.", "Don't share your security codes with anyone. Ryzon will never ask you for your codes."),
        ("Don't share your backup codes with anyone. Roblox will never ask you for your codes.", "Don't share your backup codes with anyone. Ryzon will never ask you for your codes."),
        ("href=\"'.concat(\"https://www.roblox.com/info/2sv\",'\"", "href=\"'.concat(\"https://discord.gg/M2nr4J5VtQ\",'\""),
    };

    // Translation overrides per Roblox lang bundle (Roblox.LangDynamic["namespace"]): the email and phone wording of
    // account recovery becomes the linked Discord, which is where Ryzon sends every code. Edit Profile's frame row and dialog
    // hold all of the profile decorations (brand/collectibles.js), and they are a Boost Plus perk.
    static readonly (string Namespace, (string Key, string Value)[] Strings)[] LangOverrides =
    [
        // Roblox's login page (the Add Account frame): accounts sign in with their username only.
        ("Authentication.Login",
        [
            ("Label.UsernameEmailPhone", "Username"),
            ("Label.UsernameEmail", "Username"),
            ("Label.UsernamePhone", "Username"),
        ]),
        ("Authentication.AccountRecovery",
        [
            ("Heading.RecoverAccount", "Recover your Ryzon account"),
            ("Heading.RobloxAccountRecovery", "Ryzon account recovery"),
            ("Label.UsernameEmailPhone", "Username/Discord"),
            ("Label.UsernameEmail", "Username/Discord"),
            ("Label.EnterYourUsernameEmailPhone", "Enter your username or Discord username"),
            ("Label.EmailPhone", "Discord username"),
            ("LabelEmail", "Discord"),
            ("Description.EnterEmail", "Enter your Discord username to recover your Ryzon account"),
            ("Description.EnterContactMethodAssociatedWithYourAccount", "Enter the Discord username linked to your account. We'll send the code to your Discord direct messages."),
            ("Description.SendCodeContactMethodConfirmation", "We'll send a 6-digit verification code to your Discord direct messages if that Discord is linked to a Ryzon account."),
            ("Description.EmailCodeSent", "If a Ryzon account is linked to this Discord, you'll receive a verification code. Check your Discord direct messages and message requests."),
            ("Description.EmailCodeSentForUser", "We just sent a 6-digit verification code to the Discord you provided, if it's linked to your account. Check your direct messages and message requests."),
            ("Message.Error.InvalidEmailOrPhone", "Invalid Discord username."),
            ("Message.Error.InvalidEmailOrPhoneOrRecoveryAccount", "Invalid Discord username."),
            ("Message.Error.InvalidEmail", "Invalid Discord username."),
            ("Description.TrustedLocationResetPassword", "Hi {username}, you're accessing your account from a trusted location. Reset your password now to regain access to your Ryzon account."),
            ("Heading.PasskeyUpsellModalSubtitle", "Add a Discord login before resetting your password for a quick and secure sign-in."),
        ]),
        ("Authentication.ResetPassword",
        [
            ("Heading.RecoverRobloxAccount", "Recover your Ryzon account"),
            ("Description.EmailToRecoverAccount", "Enter your Discord username to recover your Ryzon account"),
            ("MessageForgotPasswordSuccess", "Check your Discord direct messages for login instructions"),
            ("Message.EnterCodeSentToEmail", "Enter the code we just sent to your Discord."),
            ("MessageNoAccountsLinkedToEmail", "There are no accounts linked to this Discord"),
            ("MessageAccountDoesNotHaveAnEmail", "There is no Discord linked to this account"),
            ("MessageAccountNotFoundByEmail", "No account found. Please use a different Discord username."),
            ("Placeholder.Email", "Discord username"),
            ("Label.InvalidEmail", "Invalid Discord username"),
        ]),
        ("Feature.Profile",
        [
            ("Heading.ProfileFrame", "Profile decorations"),
            ("Description.ProfileFrameUpsell", "Stand out with an avatar frame, a nameplate and a profile effect."),
            ("Label.ProfileFramesUnlockBanner", "Unlock decorations with Boost Plus"),
        ]),
        // Gift Robux is paid for with the sender's own Robux (GiftingController): no card, checkout page, receipt or charge.
        ("Feature.GiftingProducts",
        [
            ("Message.Gifting.GiftingRobuxSubtitle", "Send Robux from your balance to your friends!"),
            ("Message.Gifting.CheckoutDescription", "The Robux are taken from your balance and sent right away. Gifts can't be refunded. The recipient will see your name when receiving this gift."),
            ("Message.Gifting.GiftingProductsLegalDisclosure", "Gifted Robux leave your balance as soon as you send them and can't be returned. By proceeding, you agree to the {termsLinkStart}Terms of Use{termsLinkEnd} and {privacyLinkStart}Privacy Policy{privacyLinkEnd}."),
            ("Message.Gifting.GiftingProductsLegalDisclosure.DMCCA", "Gifted Robux leave your balance as soon as you send them and can't be returned. By proceeding, you agree to the {termsLinkStart}Terms of Use{termsLinkEnd} and {privacyLinkStart}Privacy Policy{privacyLinkEnd}."),
            ("Message.Gifting.GiftingRobuxSection", "This feature lets you send Robux from your balance directly to the account of the person who shared this link. Just follow the steps to complete your gift—no codes or gift cards needed."),
            ("Message.Gifting.RequestRobuxBannerSubtitle", "Friends can send you Robux from their balance."),
            ("Message.Gifting.PurchaseNotSuccessful", "We couldn't send this gift. Make sure you have enough Robux and try again."),
            ("Message.Gifting.PurchaseUnsuccessful", "We couldn't send this gift. Make sure you have enough Robux and try again."),
            ("Description.GiftingError", "Sorry, the gift couldn't be sent. Make sure you have enough Robux and try again."),
            ("Action.Gifting.Checkout", "Send Gift"),
        ]),
        // The Buy Robux page's Request Robux section (RyzonStorePage adds it), which links to Gift Robux.
        ("Feature.BuyRobux",
        [
            ("Description.RobuxGiftSection", "Friends can send you Robux from their balance."),
        ]),
        ("Feature.Avatar",
        [
            ("Label.ProfileFramesUnlockBanner", "Unlock decorations with Boost Plus"),
        ]),
        // Roblox's "add an email" prompts (logout, purchases) ask for the account's Discord instead: brand/economy.js
        // swaps the email field for a Link Discord button.
        ("Feature.VerificationUpsell",
        [
            ("Heading.CompleteSetupOnLogout", "Link Discord Before Log Out"),
            ("Heading.PleaseAddEmail", "Link Discord"),
            ("Description.AddEmailTextStrongMessaging", "Finish setting up your account by linking your Discord. It's how you recover your account, and where your sign-in codes are sent. By skipping this step, you are accepting that you may lose access to any game progress, items, and Robux."),
            ("Description.AddEmailTextStrongMessagingU13", "Finish setting up your account by linking your Discord. It's how you recover your account, and where your sign-in codes are sent. By skipping this step, you are accepting that you may lose access to any game progress, items, and Robux."),
            ("Description.AddEmailTextOver13", "To continue with your purchase, please link your Discord."),
            ("Description.AddEmailTextUnder13", "To continue with your purchase, please link your Discord."),
            ("Action.FinishSetup", "Link Discord"),
            ("Action.AddEmailAddress", "Link Discord"),
            ("Label.EmailInputPlaceholderOver13", "Discord"),
        ]),
    ];

    static string ApplyLangOverrides(string text)
    {
        foreach (var (ns, strings) in LangOverrides)
        {
            // LangDynamic["ns"] (React bundles) or Roblox.Lang['ns'] (the translation resource bundles); keys are looked up after it.
            var at = text.IndexOf("LangDynamic[\"" + ns + "\"]", StringComparison.Ordinal);
            if (at < 0) at = text.IndexOf("Roblox.Lang['" + ns + "']", StringComparison.Ordinal);
            if (at < 0) continue;
            foreach (var (key, value) in strings)
            {
                var start = text.IndexOf("\"" + key + "\":\"", at, StringComparison.Ordinal);
                if (start < 0) start = text.IndexOf("\"" + key + "\":\"", StringComparison.Ordinal);
                if (start < 0) continue;
                var from = start + key.Length + 4;
                var end = from;
                while (end < text.Length && text[end] != '"') end += text[end] == '\\' ? 2 : 1;
                text = text[..from] + System.Text.Json.JsonEncodedText.Encode(value, System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping) + text[end..];
            }
        }
        return text;
    }

    const string FooterCss = "\n.container-footer ul{justify-content:center !important;}\n";

    public static string Apply(string text, string contentType)
    {
        if (text.Length < 200) return text;
        if (contentType.StartsWith("text/css", StringComparison.OrdinalIgnoreCase))
            return text.Contains("container-footer") && !text.Contains(".container-footer ul{justify-content:center") ? text + FooterCss : text;

        // Roblox's scripts send a page whose hostname contains sitetest1-3 (or "test" at all) to Roblox's own test
        // environments (apis.sitetest1.robloxlabs.com, lms.simulpong.com). Test sites are named like that
        // (sitetest1.<domain>), so the hostname checks are turned off.
        if (text.Contains("[\"sitetest1\",\"sitetest2\",\"sitetest3\"]")) text = text.Replace("[\"sitetest1\",\"sitetest2\",\"sitetest3\"]", "[]");
        if (text.Contains("-1===window.location.hostname.indexOf(\"test\")")) text = text.Replace("-1===window.location.hostname.indexOf(\"test\")", "!0");

                                                   
        if (text.Contains("{name:\"your-privacy-choices\""))
            text = FooterList.Replace(text, m =>
            {
                var p = Privacy.Match(m.Value);
                return p.Success ? m.Groups[1].Value + "=[" + FooterExtras + p.Value + "]" : m.Value;
            });
                                                                                         
        if (!text.Contains("{name:\"discord\"") && !text.Contains("{name:\"redeem\"") && text.Contains("labelTranslationKey:\"Label.YourPrivacyChoices\""))
            text = System.Text.RegularExpressions.Regex.Replace(text, "([QJ])=\\[(\\{name:\"your-privacy-choices\")", m => m.Groups[1].Value + "=[" + FooterExtras + m.Groups[2].Value);
                                                                                                
        if (text.Contains("{name:\"discord\"") || text.Contains("{name:\"redeem\""))
            text = text.Replace("children:[r(e.labelTranslationKey),e.postfixIcon?", "children:[e.label||r(e.labelTranslationKey),e.postfixIcon?")
                .Replace("href:ea.urlService.getUrlWithLocale(e.path,n.getRobloxLocale())", "href:e.external?e.path:ea.urlService.getUrlWithLocale(e.path,n.getRobloxLocale())")
                .Replace("target:\"_blank\",rel:\"noreferrer\",onClick:function(t){var r;return r=e.name", "target:e.target||\"_blank\",rel:\"noreferrer\",onClick:function(t){var r;return r=e.name");
                                                           
        if (text.Contains("Label.OfficialStore")) text = NavBlock.Replace(text, "");
        if (text.Contains("Label.Newsroom") || text.Contains("Label.GiftCards"))
            foreach (var n in NavNodes) text = n.Replace(text, "");

        if (text.Contains("Label.sQuickLogin") && text.Contains("settingsUrl:"))
            foreach (var i in MenuItems) text = i.Replace(text, "");
                             
        if (text.Contains("\"Title.NoGpcDetected\""))
        {
            text = text.Replace("\"Title.NoGpcDetected\":\"No opt out signal currently detected\"", "\"Title.NoGpcDetected\":\"Ryzon doesn't use your data\"");
            text = text.Replace("\"Body.GpcMissingSettingIneligible\":\"You can use the Global Privacy Control (GPC) to opt-out of the sale and sharing of your personal information from your browser. No GPC signal is currently detected.{lineBreak}{lineBreak}{aTagStart}Learn more{aTagEnd} about Ryzon ads preferences.\"",
                "\"Body.GpcMissingSettingIneligible\":\"We don't sell or share your personal information and we don't use it for advertising, so there is nothing to opt out of.{lineBreak}{lineBreak}No action is needed.\"");
        }
        // Gift Robux (GiftingProducts): a gift is paid for with the sender's Robux (GiftingController), so each amount's
        // price tag is that many Robux instead of a card price.
        if (text.Contains("gift-product-content")) text = GiftPrice.Replace(text, m =>
            $"(0,{m.Groups[1].Value}.jsxs)(\"span\",{{className:\"text-robux\",children:[(0,{m.Groups[1].Value}.jsx)(\"span\",{{className:\"icon-robux-16x16\"}}),Number({m.Groups[2].Value}.amount).toLocaleString()]}})");
        // Buy Robux › Send Robux: Roblox's friend picker deep-links into the app's currency transfer screen
        // (roblox://navigation/currency_transfer), which the 0.742 app doesn't have. The picked friend goes to Gift Robux
        // instead, which sends from the balance.
        // /plus heading: Roblox's plan name (Label.Blackbird, "Ryzon Plus"), or the member's own plan when the page names one
        // (Live2026Controller.Premium sets window.__rzPlanName = "Boost Plus"). The hook is still called every render.
        if (text.Contains("\"Label.Blackbird\")")) text = PlanName.Replace(text, m =>
            $"{m.Groups[1].Value}=(function(v){{return window.__rzPlanName||v}})((0,(0,{m.Groups[2].Value}.useTranslation)().translate)(\"Label.Blackbird\"))");
        if (text.Contains("transferorigination:\"buyRobux\"")) text = SendTransfer.Replace(text, m =>
            $"window.location.assign(\"/gift-robux?user=\"+encodeURIComponent({m.Groups[1].Value}))");
        foreach (var (from, to) in TwoStep) if (text.Contains(from)) text = text.Replace(from, to);
        // People search refuses keywords under 3 characters; staff can give out 1-letter usernames, so they must be searchable.
        if (text.Contains("pageData:{keywordMinLength:3}")) text = text.Replace("pageData:{keywordMinLength:3}", "pageData:{keywordMinLength:1}");
        if (text.Contains("LangDynamic[") || text.Contains("Roblox.Lang['")) text = ApplyLangOverrides(text);
        if ((text.Contains("\"Heading.TiredOfPasswordsUpsell\"") || text.Contains("Passkey") || text.Contains("\"Label.Email\"")))
        {
            foreach (var (from, to) in DiscordLogin) if (text.Contains(from)) text = text.Replace(from, to);
            text = PasskeyString.Replace(text, m => "\"" + m.Groups[1].Value + "\":\"" + m.Groups[2].Value
                .Replace("Passkeys", "Discord Logins").Replace("passkeys", "Discord logins").Replace("Passkey", "Discord Login").Replace("passkey", "Discord login") + "\"");
        }
        return text;
    }

    // Passkeys are Discord logins: the Ryzon bot DMs a code to the linked Discord account (discord.js, PasskeyController), and the
    // account's email is its linked Discord, so the Account info strings say Discord where Roblox says passkey or email.
    static readonly System.Text.RegularExpressions.Regex PasskeyString = new(
        "\"((?:[A-Za-z]+\\.)*[A-Za-z]*(?:Passkey|Fido)[A-Za-z.]*)\":\"((?:[^\"\\\\]|\\\\.)*)\"", System.Text.RegularExpressions.RegexOptions.Compiled);

    static readonly (string From, string To)[] DiscordLogin =
    {
        ("\"Description.PasskeysUpsellDescription\":\"Log in with your fingerprint, face ID, or screen lock.\"", "\"Description.PasskeysUpsellDescription\":\"Log in with a code sent to your Discord direct messages.\""),
        ("\"Description.PasskeysSecurityWarning\":\"Passkeys are the most secure and easy way to log in to your Roblox account. For security, only set up passkeys on your personal devices.\"",
         "\"Description.PasskeysSecurityWarning\":\"Discord logins let you sign in with a code the Ryzon bot sends to your Discord direct messages. Only add one if you control the linked Discord account.\""),
        ("\"Description.PasskeyMayStillAppear\":\"Until you remove this passkey from your browser, device, or password manager, you may still see it as an sign-in option.\"",
         "\"Description.PasskeyMayStillAppear\":\"You can add a Discord login again at any time from Account info.\""),
        ("\"Description.CheckingPasskeyCompatibility\":\"Checking device compatibility for passkeys...\"", "\"Description.CheckingPasskeyCompatibility\":\"Checking your Discord link...\""),
        ("\"Response.PasskeyAlreadyCreated\":\"A passkey has already been created on this device.\"", "\"Response.PasskeyAlreadyCreated\":\"A Discord login has already been added.\""),
        // Account info's Email row is a real email again (Site/Security/EmailVerification), so its labels stay Roblox's.
        ("\"Heading.Dialog.VerifiedEmailRequired\":\"Verified Email Required\"", "\"Heading.Dialog.VerifiedEmailRequired\":\"Discord Required\""),
        ("\"Label.Dialog.VerifiedEmail\":\"Verified email:\"", "\"Label.Dialog.VerifiedEmail\":\"Linked Discord:\""),
        ("\"Description.Dialog.EmailProvideAndVerifyWarning\":\"You must provide and verify your email before you can change your username.\"", "\"Description.Dialog.EmailProvideAndVerifyWarning\":\"You must link your Discord account before you can change your username.\""),
        ("\"Description.Dialog.EmailVerifyWarning\":\"You must verify your email before you can change your username.\"", "\"Description.Dialog.EmailVerifyWarning\":\"You must link your Discord account before you can change your username.\""),
        ("\"Description.Dialog.MissingEmailUsername\":\"You must provide and verify your email before you can change your username.\"", "\"Description.Dialog.MissingEmailUsername\":\"You must link your Discord account before you can change your username.\""),
        ("\"Description.Dialog.UnverifiedEmailUsername\":\"You must verify your email before you can change your username.\"", "\"Description.Dialog.UnverifiedEmailUsername\":\"You must link your Discord account before you can change your username.\""),
        ("\"Description.Dialog.MissingEmailAccountPin\":\"You must provide and verify your email before you can add a PIN.\"", "\"Description.Dialog.MissingEmailAccountPin\":\"You must link your Discord account before you can add a PIN.\""),
        ("\"Description.Dialog.UnverifiedEmailAccountPin\":\"You must verify your email before you can add a PIN.\"", "\"Description.Dialog.UnverifiedEmailAccountPin\":\"You must link your Discord account before you can add a PIN.\""),
        ("\"Description.Dialog.MissingEmailAccountPinDelete\":\"You must provide and verify your email before you can delete your PIN.\"", "\"Description.Dialog.MissingEmailAccountPinDelete\":\"You must link your Discord account before you can delete your PIN.\""),
        ("\"Description.Dialog.UnverifiedEmailAccountPinDelete\":\"You must verify your email before you can delete your PIN.\"", "\"Description.Dialog.UnverifiedEmailAccountPinDelete\":\"You must link your Discord account before you can delete your PIN.\""),
    };
}
