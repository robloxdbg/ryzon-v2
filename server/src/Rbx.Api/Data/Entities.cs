namespace Rbx.Api.Data;


public enum RowSource { User = 0, DevFixture = 1, Operator = 2 }

public class User
{
    public long Id { get; set; }
    public string Username { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public DateOnly Birthdate { get; set; }
    public bool IsUnder13 { get; set; }
    public string About { get; set; } = "";
    public long Robux { get; set; }
    
    public bool HasVerifiedBadge { get; set; }
    
    public string Status { get; set; } = "";
    
    public DateTime? LastOnlineAt { get; set; }
    
    public bool InventoryPublic { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public RowSource Source { get; set; }
    
    public long? PrimaryGroupId { get; set; }
    
    public string Settings { get; set; } = "{}";
    
    public bool IsAdmin { get; set; }
    
    public string? Email { get; set; }
    
    public int Gender { get; set; } = 1;
}


public class AdminAuditEntry
{
    public long Id { get; set; }
    public long AdminUserId { get; set; }
    public string Action { get; set; } = "";
    public string TargetType { get; set; } = "";
    public long TargetId { get; set; }
    public string Details { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class Session
{
    public string TokenHash { get; set; } = ""; 
    public long UserId { get; set; }
    public User User { get; set; } = null!;
    public string Csrf { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAt { get; set; }
}

public class FriendRequest
{
    public long FromUserId { get; set; }
    public long ToUserId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}


                                                                                                                                                                    
public class TrustedFriend
{
    public long UserId { get; set; }
    public long FriendId { get; set; }
    public bool Accepted { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class Friendship
{
    public long UserA { get; set; }
    public long UserB { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class Follow
{
    public long FollowerId { get; set; }
    public long FolloweeId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public enum JoinMode { Anyone = 0, Manual = 1 }

public class Group
{
    public string ConfigurationJson { get; set; } = "{}";
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public long OwnerId { get; set; }
    public User Owner { get; set; } = null!;
    public JoinMode JoinMode { get; set; }
    public long Funds { get; set; }
    
    public string? ShoutBody { get; set; }
    public long? ShoutPosterId { get; set; }
    public DateTime? ShoutCreatedAt { get; set; }
    public DateTime? ShoutUpdatedAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public RowSource Source { get; set; }
    public bool HasVerifiedBadge { get; set; }
}

public class GroupRole
{
    public string PermissionsJson { get; set; } = "{}";
    public string Description { get; set; } = "";
    public long Id { get; set; }
    public long GroupId { get; set; }
    public string Name { get; set; } = "";
    public int Rank { get; set; } 
    public bool CanPostWall { get; set; } = true;
    public bool CanDeleteWall { get; set; }
    public bool CanManageMembers { get; set; }
    public bool CanPostShout { get; set; }
}

public class GroupMember
{
    public long GroupId { get; set; }
    public long UserId { get; set; }
    public User User { get; set; } = null!;
    public long RoleId { get; set; }
    public GroupRole Role { get; set; } = null!;
    public DateTime JoinedAt { get; set; } = DateTime.UtcNow;
}

public class GroupJoinRequest
{
    public long GroupId { get; set; }
    public long UserId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class GroupWallPost
{
    public long Id { get; set; }
    public long GroupId { get; set; }
    public long AuthorId { get; set; }
    public User Author { get; set; } = null!;
    public string Body { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public enum TransactionKind { Purchase, Sale, CurrencyPurchase, PremiumStipend, GroupPayout, Adjustment, Trade, ResalePurchase, ResaleSale, GiftSent, GiftReceived }


public class Transaction
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public TransactionKind Kind { get; set; }
    public string Description { get; set; } = "";
    public long? CounterpartyUserId { get; set; }
    public long? CounterpartyGroupId { get; set; }
    public long Amount { get; set; } 
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public RowSource Source { get; set; }
}

// A sale's payout, held as Pending Robux until ReleaseAt (Economy/PendingRobux.cs). Exactly one of UserId and GroupId is set.
public class UsernameHistory
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public string Username { get; set; } = "";
    public DateTime ChangedAt { get; set; }
}

public class SalePayout
{
    public long Id { get; set; }
    public long? UserId { get; set; }
    public long? GroupId { get; set; }
    public long? TransactionId { get; set; }
    public Transaction? Transaction { get; set; }
    public long? CatalogItemId { get; set; }
    public long BuyerId { get; set; }
    public long Amount { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime ReleaseAt { get; set; }
    public DateTime? ReleasedAt { get; set; }
}

public enum ModerationKind { Warning, Ban, Terminate }

public class ModerationAction
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public ModerationKind Kind { get; set; }
    public string Reason { get; set; } = "";
    public string Note { get; set; } = "";
    public string OffensiveItem { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? EndsAt { get; set; } 
    public bool Acknowledged { get; set; }
}

public enum ItemType { Asset = 1, Bundle = 2 }
public enum CreatorType { User = 1, Group = 2 }


public class CatalogItem
{
    public long Id { get; set; }
    public ItemType ItemType { get; set; } = ItemType.Asset;
    public int AssetTypeId { get; set; }            
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public CreatorType CreatorType { get; set; }
    public long CreatorTargetId { get; set; }       
    public bool IsForSale { get; set; }
    public long? PriceRobux { get; set; }           
    public bool PremiumOnly { get; set; }
    public int? TotalQuantity { get; set; }         
    public int? RemainingQuantity { get; set; }
    
    public long RecentAveragePrice { get; set; }
    public DateTime? OffSaleAt { get; set; }        
    public long FavoriteCount { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public RowSource Source { get; set; }
    
    
    public long? SourceAssetId { get; set; }
    
    public LimitedKind Limited { get; set; }
    
    
    public int? BundleType { get; set; }
    
    public DateTime? TakenDownAt { get; set; }
    public string TakedownReason { get; set; } = "";
}



public class Badge
{
    public long Id { get; set; }
    public long UniverseId { get; set; }
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public bool IsEnabled { get; set; } = true;
    public long? IconImageAssetId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public class UserBadge
{
    public long UserId { get; set; }
    public long BadgeId { get; set; }
    public DateTime AwardedAt { get; set; } = DateTime.UtcNow;
}


public class BundleItem
{
    public long BundleId { get; set; }          
    public long CatalogItemId { get; set; }     
    public CatalogItem Item { get; set; } = null!;
}

public enum LimitedKind { None = 0, Limited = 1, LimitedUnique = 2 }

public enum AcquisitionKind { Purchase = 1, CreatorCopy = 2, Grant = 3 }


public class UserAsset
{
    public long Id { get; set; }                    
    public long UserId { get; set; }
    public long CatalogItemId { get; set; }
    public CatalogItem Item { get; set; } = null!;
    public AcquisitionKind Acquisition { get; set; }
    public int? SerialNumber { get; set; }          
    public long? PurchaseTransactionId { get; set; }
    public long PricePaid { get; set; }
    public DateTime AcquiredAt { get; set; } = DateTime.UtcNow;
    
    public bool Collectible { get; set; }
    
    public long? ResalePrice { get; set; }
}


public class ResaleSale
{
    public long Id { get; set; }
    public long CatalogItemId { get; set; }
    public long UserAssetId { get; set; }
    public long SellerId { get; set; }
    public long BuyerId { get; set; }
    public long Price { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}


public enum TradeStatus { Open = 0, Completed = 1, Declined = 2, Expired = 3, Countered = 4, RejectedDueToError = 5 }


public class Trade
{
    public long Id { get; set; }
    public long SenderId { get; set; }
    public long RecipientId { get; set; }
    public TradeStatus Status { get; set; }
    public long SenderRobux { get; set; }
    public long RecipientRobux { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAt { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public List<TradeItem> Items { get; set; } = [];
}


public class TradeItem
{
    public long Id { get; set; }
    public long TradeId { get; set; }
    public long UserAssetId { get; set; }
    public UserAsset Asset { get; set; } = null!;
    public bool IsSenderSide { get; set; }
}

public enum NotificationCategory { FriendRequestReceived = 1, FriendRequestAccepted = 2, GroupJoinRequestAccepted = 3, GroupJoinRequestReceived = 4, ItemSold = 5, PremiumStarted = 6, PremiumStipend = 7, PremiumExpired = 8, PrivateMessageReceived = 9, UgcReviewed = 10 }

public class Notification
{
    public string Detail { get; set; } = "";
    public long Id { get; set; }
    public long UserId { get; set; }
    public NotificationCategory Category { get; set; }
    public long? ActorUserId { get; set; }
    public long? GroupId { get; set; }
    public long? CatalogItemId { get; set; }
    public long? Amount { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ReadAt { get; set; }
                                                                                                                                       
    public DateTime? InteractedAt { get; set; }
}


public class PremiumMembership
{
    public long UserId { get; set; }
    public int Tier { get; set; }                   
    public DateTime StartedAt { get; set; }
    public DateTime CurrentPeriodStart { get; set; }
    public DateTime ExpiresAt { get; set; }
    public bool RenewalEnabled { get; set; } = true;
    public DateTime? LastStipendPeriodStart { get; set; } 
    public RowSource Source { get; set; }
}


public class Experience
{
    public long Id { get; set; }                 
    public long RootPlaceId { get; set; }        
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public CreatorType CreatorType { get; set; }
    public long CreatorTargetId { get; set; }
    public bool IsPublic { get; set; } = true;
    public int MaxPlayers { get; set; } = 10;
    
    public string? Genre { get; set; }
    public long Visits { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public RowSource Source { get; set; }
}

                                                                                                                 
// Icon is the experience's square icon, not part of the thumbnail gallery.
public enum GameMediaKind { Image = 1, YouTubeVideo = 33, Icon = 100 }

public class GameMedia
{
    public long Id { get; set; }
    public long ExperienceId { get; set; }
    public GameMediaKind Kind { get; set; }
    public string? FileName { get; set; }
    public string? ContentType { get; set; }
    public string? VideoId { get; set; }
    public string Title { get; set; } = "";
    public int Position { get; set; }
    public long UploadedByUserId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class ExperienceVote
{
    public long ExperienceId { get; set; }
    public long UserId { get; set; }
    public bool Up { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}


public class ExperiencePlay
{
    public long UserId { get; set; }
    public long ExperienceId { get; set; }
    public DateTime LastPlayedAt { get; set; } = DateTime.UtcNow;
    public long SecondsPlayed { get; set; }
}

public enum ConversationType { OneToOne = 1, Group = 2 }


public class Conversation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public ConversationType Type { get; set; }
    public string? Name { get; set; }
    public long CreatedBy { get; set; }
    
    public string? OneToOneKey { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public class ConversationParticipant
{
    public Guid ConversationId { get; set; }
    public long UserId { get; set; }
    public DateTime JoinedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastReadAt { get; set; }
}


public class ChatMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ConversationId { get; set; }
    public long SenderUserId { get; set; }
    public string Content { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public enum SocialNetwork { Facebook = 1, Twitter = 2, YouTube = 3, Twitch = 4 }


public class UserSocialLink
{
    public long UserId { get; set; }
    public SocialNetwork Network { get; set; }
    public string Url { get; set; } = "";
}


public class UserAlias
{
    public long OwnerUserId { get; set; }
    public long TargetUserId { get; set; }
    public string Tag { get; set; } = "";
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}


public class ExperienceFavorite
{
    public long UserId { get; set; }
    public long ExperienceId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}


public class ExperienceFollow
{
    public long UserId { get; set; }
    public long ExperienceId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}



public static class Genres
{
    public static readonly string[] All =
    [
        "Action", "Adventure", "Entertainment", "Obby & Platformer", "Party & Casual", "Puzzle", "RPG", "Roleplay & Avatar Sim",
        "Shooter", "Shopping", "Simulation", "Social", "Sports & Racing", "Strategy", "Survival",
    ];
}

public enum GroupImageKind { Emblem = 1, Cover = 2 }
public enum ReviewStatus { Pending = 0, Approved = 1, Rejected = 2 }





                                                                                                                                     
public class UgcSubmission
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public string Method { get; set; } = "Link";                                              
    public long? SourceAssetId { get; set; }
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public int AssetTypeId { get; set; }
    public string? FileName { get; set; }                                              
    public string TemplateJson { get; set; } = "{}";                                                                                
    public ReviewStatus Status { get; set; }
    public string Reason { get; set; } = "";
    public long? CatalogItemId { get; set; }
    public long? ReviewedByUserId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ReviewedAt { get; set; }
}


public class GroupImage
{
    public long Id { get; set; }
    public long GroupId { get; set; }
    public GroupImageKind Kind { get; set; }
    public string FileName { get; set; } = "";     
    public string ContentType { get; set; } = "";
    public int Width { get; set; }
    public int Height { get; set; }
    public long UploadedByUserId { get; set; }
    public ReviewStatus Status { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ReviewedAt { get; set; }
}


public class ItemFavorite
{
    public long UserId { get; set; }
    public long CatalogItemId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}


public class UserAvatar
{
    public long UserId { get; set; }
    public string AvatarType { get; set; } = "R15";          
    public int HeadColorId { get; set; } = 194;             
    public int TorsoColorId { get; set; } = 194;
    public int RightArmColorId { get; set; } = 194;
    public int LeftArmColorId { get; set; } = 194;
    public int RightLegColorId { get; set; } = 194;
    public int LeftLegColorId { get; set; } = 194;
    public double Height { get; set; } = 1;
    public double Width { get; set; } = 1;
    public double Head { get; set; } = 1;
    public double Depth { get; set; } = 1;
    public double Proportion { get; set; }
    public double BodyType { get; set; }
                                                                                                                                                           
    public string? ThumbnailCustomizations { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}




public class UserBlock
{
    public long BlockerId { get; set; }
    public long BlockedId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}





public class SystemMessage
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public long? SenderId { get; set; }
    public string Subject { get; set; } = "";
    public string Body { get; set; } = "";       
    public bool IsRead { get; set; }
    public bool IsArchived { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public class UserOutfit
{
    public long Id { get; set; }
    public long? SourceBundleId { get; set; }
    // A body bundle's head-only outfit (the Heads tab's "<bundle> Head"), as Roblox gives bundles that carry a head.
    public long? SourceHeadBundleId { get; set; }
    public string[]? BodyColor3s { get; set; }
    public long UserId { get; set; }
    public string Name { get; set; } = "";
    public string AvatarType { get; set; } = "R6";
    public int[] BodyColorIds { get; set; } = [194, 194, 194, 194, 194, 194]; 
    public double Height { get; set; } = 1; public double Width { get; set; } = 1; public double Head { get; set; } = 1;
    public double Depth { get; set; } = 1; public double Proportion { get; set; } public double BodyType { get; set; }
    public long[] CatalogItemIds { get; set; } = [];
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

// An item the user pinned to their profile's Collections ("Add to Profile" on the item page)
public class ProfileShowcaseItem
{
    public long UserId { get; set; }
    public long CatalogItemId { get; set; }
    public DateTime AddedAt { get; set; } = DateTime.UtcNow;
}

public class UserWornItem
{
    public long UserId { get; set; }
    public long CatalogItemId { get; set; }
    public CatalogItem Item { get; set; } = null!;
                                                                                                                         
    public string? Meta { get; set; }
}


public class InviteKey
{
    public long Id { get; set; }
    public string Code { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public long? CreatedByUserId { get; set; }
    public long? UsedByUserId { get; set; }
    public DateTime? UsedAt { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public bool IsRevoked { get; set; }
    public int MaxUses { get; set; } = 1;
    public int Uses { get; set; }
}

public class EconomyAccount
{
    public long UserId { get; set; }
    public DateTime? LastDailyClaimAt { get; set; }
    public int DailyStreak { get; set; }
    public DateTime? PlusPeriodStart { get; set; }
    public int PlusPaidThisPeriod { get; set; }
    public string? DiscordId { get; set; }
    public string? LinkCodeHash { get; set; }
    public DateTime? LinkCodeExpiresAt { get; set; }
    public bool DiscordMember { get; set; }
    public bool DiscordBooster { get; set; }
    public DateTime? DiscordVerifiedAt { get; set; }
}


                                                                                                     
public class RedeemCode
{
    public long Id { get; set; }
                                                 
    public string Code { get; set; } = "";
    public long Robux { get; set; }
    public long? CatalogItemId { get; set; }
    public int MaxUses { get; set; } = 1;
    public int Uses { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public string Note { get; set; } = "";
    public long CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string? Requirement { get; set; } // RedeemController.RequirementErrorAsync
}

public class RedeemCodeUse
{
    public long CodeId { get; set; }
    public long UserId { get; set; }
    public DateTime At { get; set; } = DateTime.UtcNow;
}
