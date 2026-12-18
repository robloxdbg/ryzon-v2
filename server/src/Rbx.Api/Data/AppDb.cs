using Microsoft.EntityFrameworkCore;

namespace Rbx.Api.Data;

public class AppDb(DbContextOptions<AppDb> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<InviteKey> InviteKeys => Set<InviteKey>();
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<FriendRequest> FriendRequests => Set<FriendRequest>();
    public DbSet<TrustedFriend> TrustedFriends => Set<TrustedFriend>();
    public DbSet<RedeemCode> RedeemCodes => Set<RedeemCode>();
    public DbSet<RedeemCodeUse> RedeemCodeUses => Set<RedeemCodeUse>();
    public DbSet<Friendship> Friendships => Set<Friendship>();
    public DbSet<Follow> Follows => Set<Follow>();
    public DbSet<Group> Groups => Set<Group>();
    public DbSet<GroupRole> GroupRoles => Set<GroupRole>();
    public DbSet<GroupMember> GroupMembers => Set<GroupMember>();
    public DbSet<GroupJoinRequest> GroupJoinRequests => Set<GroupJoinRequest>();
    public DbSet<GroupWallPost> GroupWallPosts => Set<GroupWallPost>();
    public DbSet<Transaction> Transactions => Set<Transaction>();
    public DbSet<SalePayout> SalePayouts => Set<SalePayout>();
    public DbSet<UsernameHistory> UsernameHistory => Set<UsernameHistory>();
    public DbSet<ModerationAction> ModerationActions => Set<ModerationAction>();
    public DbSet<CatalogItem> CatalogItems => Set<CatalogItem>();
    public DbSet<UserAsset> UserAssets => Set<UserAsset>();
    public DbSet<Trade> Trades => Set<Trade>();
    public DbSet<ResaleSale> ResaleSales => Set<ResaleSale>();
    public DbSet<UserOutfit> UserOutfits => Set<UserOutfit>();
    public DbSet<SystemMessage> SystemMessages => Set<SystemMessage>();
    public DbSet<UserBlock> UserBlocks => Set<UserBlock>();
    public DbSet<BundleItem> BundleItems => Set<BundleItem>();
    public DbSet<Badge> Badges => Set<Badge>();
    public DbSet<AdminAuditEntry> AdminAudit => Set<AdminAuditEntry>();
    public DbSet<UserBadge> UserBadges => Set<UserBadge>();
    public DbSet<TradeItem> TradeItems => Set<TradeItem>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<PremiumMembership> PremiumMemberships => Set<PremiumMembership>();
    public DbSet<Experience> Experiences => Set<Experience>();
    public DbSet<ExperienceVote> ExperienceVotes => Set<ExperienceVote>();
    public DbSet<ExperiencePlay> ExperiencePlays => Set<ExperiencePlay>();
    public DbSet<Conversation> Conversations => Set<Conversation>();
    public DbSet<ConversationParticipant> ConversationParticipants => Set<ConversationParticipant>();
    public DbSet<ChatMessage> ChatMessages => Set<ChatMessage>();
    public DbSet<UserSocialLink> UserSocialLinks => Set<UserSocialLink>();
    public DbSet<UserAlias> UserAliases => Set<UserAlias>();
    public DbSet<ExperienceFavorite> ExperienceFavorites => Set<ExperienceFavorite>();
    public DbSet<ExperienceFollow> ExperienceFollows => Set<ExperienceFollow>();
    public DbSet<GroupImage> GroupImages => Set<GroupImage>();
    public DbSet<GameMedia> GameMedia => Set<GameMedia>();
    public DbSet<UgcSubmission> UgcSubmissions => Set<UgcSubmission>();
    public DbSet<ItemFavorite> ItemFavorites => Set<ItemFavorite>();
    public DbSet<UserAvatar> UserAvatars => Set<UserAvatar>();
    public DbSet<UserWornItem> UserWornItems => Set<UserWornItem>();
    public DbSet<ProfileShowcaseItem> ProfileShowcase => Set<ProfileShowcaseItem>();

    public DbSet<EconomyAccount> EconomyAccounts => Set<EconomyAccount>();

    protected override void OnModelCreating(ModelBuilder m)
    {
        m.HasPostgresExtension("citext");
        m.Entity<EconomyAccount>(e =>
        {
            e.ToTable("economy_accounts");
            e.HasKey(x => x.UserId);
            e.HasIndex(x => x.DiscordId).IsUnique();
            e.HasIndex(x => x.LinkCodeHash).IsUnique();
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        m.Entity<User>(e =>
        {
            e.ToTable("users");
            e.Property(x => x.Username).HasColumnType("citext").HasMaxLength(20);
            e.HasIndex(x => x.Username).IsUnique();
            e.Property(x => x.DisplayName).HasMaxLength(20);
            e.Property(x => x.About).HasMaxLength(1000);
            e.ToTable(t => t.HasCheckConstraint("ck_users_robux_nonneg", "\"Robux\" >= 0"));
            e.Property(x => x.Status).HasMaxLength(254);
        });
        m.Entity<InviteKey>(e =>
        {
            e.ToTable("invite_keys");
            e.Property(x => x.Code).HasMaxLength(64);
            e.HasIndex(x => x.Code).IsUnique();
            e.HasIndex(x => x.CreatedAt);
        });
        m.Entity<Session>(e =>
        {
            e.ToTable("sessions");
            e.HasKey(x => x.TokenHash);
            e.HasIndex(x => x.UserId);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<RedeemCode>(e => { e.ToTable("redeem_codes"); e.HasKey(x => x.Id); e.HasIndex(x => x.Code).IsUnique(); });
        m.Entity<RedeemCodeUse>(e => { e.ToTable("redeem_code_uses"); e.HasKey(x => new { x.CodeId, x.UserId }); });
        m.Entity<TrustedFriend>(e => { e.ToTable("trusted_friends"); e.HasKey(x => new { x.UserId, x.FriendId }); });
        m.Entity<FriendRequest>(e =>
        {
            e.ToTable("friend_requests", t => t.HasCheckConstraint("ck_fr_not_self", "\"FromUserId\" <> \"ToUserId\""));
            e.HasKey(x => new { x.FromUserId, x.ToUserId });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.FromUserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.ToUserId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<Friendship>(e =>
        {
            e.ToTable("friendships", t => t.HasCheckConstraint("ck_friend_order", "\"UserA\" < \"UserB\""));
            e.HasKey(x => new { x.UserA, x.UserB });
            e.HasIndex(x => x.UserB);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserA).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserB).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<Follow>(e =>
        {
            e.ToTable("follows", t => t.HasCheckConstraint("ck_follow_not_self", "\"FollowerId\" <> \"FolloweeId\""));
            e.HasKey(x => new { x.FollowerId, x.FolloweeId });
            e.HasIndex(x => x.FolloweeId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.FollowerId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.FolloweeId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<Group>(e =>
        {
            e.ToTable("groups", t => t.HasCheckConstraint("ck_groups_funds_nonneg", "\"Funds\" >= 0"));
            e.Property(x => x.Name).HasColumnType("citext").HasMaxLength(50);
            e.HasIndex(x => x.Name).IsUnique();
            e.Property(x => x.Description).HasMaxLength(1000);
            e.HasOne(x => x.Owner).WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.ShoutBody).HasMaxLength(255);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.ShoutPosterId).OnDelete(DeleteBehavior.SetNull);
        });
        m.Entity<GroupRole>(e =>
        {
            e.ToTable("group_roles", t => t.HasCheckConstraint("ck_role_rank", "\"Rank\" BETWEEN 0 AND 255"));
            e.HasIndex(x => new { x.GroupId, x.Rank }).IsUnique();
            e.Property(x => x.Name).HasMaxLength(100);
            e.HasOne<Group>().WithMany().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<GroupMember>(e =>
        {
            e.ToTable("group_members");
            e.HasKey(x => new { x.GroupId, x.UserId });
            e.HasIndex(x => x.UserId);
            e.HasOne<Group>().WithMany().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Role).WithMany().HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<GroupJoinRequest>(e =>
        {
            e.ToTable("group_join_requests");
            e.HasKey(x => new { x.GroupId, x.UserId });
            e.HasOne<Group>().WithMany().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<GroupWallPost>(e =>
        {
            e.ToTable("group_wall_posts");
            e.Property(x => x.Body).HasMaxLength(500);
            e.HasIndex(x => new { x.GroupId, x.Id });
            e.HasOne<Group>().WithMany().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Author).WithMany().HasForeignKey(x => x.AuthorId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<Transaction>(e =>
        {
            e.ToTable("transactions");
            e.HasIndex(x => new { x.UserId, x.Id });
            e.Property(x => x.Description).HasMaxLength(200);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<UsernameHistory>(e =>
        {
            e.ToTable("username_history");
            e.HasIndex(x => new { x.UserId, x.ChangedAt });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<SalePayout>(e =>
        {
            e.ToTable("sale_payouts");
            e.HasIndex(x => new { x.UserId, x.ReleasedAt });
            e.HasIndex(x => new { x.GroupId, x.ReleasedAt });
            e.HasIndex(x => x.ReleaseAt).HasFilter("\"ReleasedAt\" IS NULL");
            e.HasIndex(x => x.TransactionId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Group>().WithMany().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Transaction).WithMany().HasForeignKey(x => x.TransactionId).OnDelete(DeleteBehavior.SetNull);
        });
        m.Entity<ModerationAction>(e =>
        {
            e.ToTable("moderation_actions");
            e.HasIndex(x => x.UserId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<CatalogItem>(e =>
        {
            e.ToTable("catalog_items", t =>
            {
                t.HasCheckConstraint("ck_item_price", "\"PriceRobux\" IS NULL OR \"PriceRobux\" >= 0");
                t.HasCheckConstraint("ck_item_sale_has_price", "NOT \"IsForSale\" OR \"PriceRobux\" IS NOT NULL");
                t.HasCheckConstraint("ck_item_stock", "\"RemainingQuantity\" IS NULL OR (\"RemainingQuantity\" >= 0 AND \"RemainingQuantity\" <= \"TotalQuantity\")");
            });
            e.Property(x => x.Name).HasMaxLength(50);
            e.Property(x => x.Description).HasMaxLength(1000);
            e.HasIndex(x => x.AssetTypeId);
            e.HasIndex(x => new { x.CreatorType, x.CreatorTargetId });
            e.HasIndex(x => x.CreatedAt);
        });
        m.Entity<UserAsset>(e =>
        {
            e.ToTable("user_assets");
            
            e.HasIndex(x => new { x.UserId, x.CatalogItemId }).IsUnique().HasFilter("NOT \"Collectible\"");
            e.HasIndex(x => new { x.CatalogItemId, x.SerialNumber }).IsUnique();
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Item).WithMany().HasForeignKey(x => x.CatalogItemId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<AdminAuditEntry>(e => { e.ToTable("admin_audit"); e.HasIndex(x => new { x.TargetType, x.TargetId }); e.HasIndex(x => x.CreatedAt); });
        m.Entity<Badge>(e =>
        {
            e.ToTable("badges");
            e.HasIndex(x => x.UniverseId);
            e.HasOne<Experience>().WithMany().HasForeignKey(x => x.UniverseId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<UserBadge>(e =>
        {
            e.ToTable("user_badges");
            e.HasKey(x => new { x.UserId, x.BadgeId });
            e.HasIndex(x => new { x.BadgeId, x.AwardedAt });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Badge>().WithMany().HasForeignKey(x => x.BadgeId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<BundleItem>(e =>
        {
            e.ToTable("bundle_items");
            e.HasKey(x => new { x.BundleId, x.CatalogItemId });
            e.HasOne<CatalogItem>().WithMany().HasForeignKey(x => x.BundleId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Item).WithMany().HasForeignKey(x => x.CatalogItemId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<SystemMessage>(e =>
        {
            e.ToTable("system_messages");
            e.HasIndex(x => new { x.UserId, x.IsArchived, x.Id });
            e.HasIndex(x => new { x.SenderId, x.Id });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.SenderId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<UserBlock>(e =>
        {
            e.ToTable("user_blocks");
            e.HasKey(x => new { x.BlockerId, x.BlockedId });
            e.HasIndex(x => x.BlockedId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.BlockerId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.BlockedId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<UserOutfit>(e =>
        {
            e.ToTable("user_outfits");
            e.HasIndex(x => x.SourceBundleId).IsUnique();
            e.HasOne<CatalogItem>().WithMany().HasForeignKey(x => x.SourceBundleId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.SourceHeadBundleId).IsUnique();
            e.HasOne<CatalogItem>().WithMany().HasForeignKey(x => x.SourceHeadBundleId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.UserId, x.UpdatedAt });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<ResaleSale>(e =>
        {
            e.ToTable("resale_sales");
            e.HasIndex(x => new { x.CatalogItemId, x.CreatedAt });
            e.HasOne<CatalogItem>().WithMany().HasForeignKey(x => x.CatalogItemId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<Trade>(e =>
        {
            e.ToTable("trades");
            e.HasIndex(x => new { x.SenderId, x.Status });
            e.HasIndex(x => new { x.RecipientId, x.Status });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.SenderId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.RecipientId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Items).WithOne().HasForeignKey(x => x.TradeId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<TradeItem>(e =>
        {
            e.ToTable("trade_items");
            e.HasIndex(x => x.UserAssetId);
            e.HasOne(x => x.Asset).WithMany().HasForeignKey(x => x.UserAssetId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<Notification>(e =>
        {
            e.ToTable("notifications");
            e.HasIndex(x => new { x.UserId, x.Id });
            e.HasIndex(x => new { x.UserId, x.ReadAt });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<PremiumMembership>(e =>
        {
            e.ToTable("premium_memberships", t => t.HasCheckConstraint("ck_premium_tier", "\"Tier\" IN (150, 2000)"));
            e.HasKey(x => x.UserId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        m.HasSequence<long>("place_ids").StartsAt(1);
        m.Entity<Experience>(e =>
        {
            e.ToTable("experiences", t => t.HasCheckConstraint("ck_experience_maxplayers", "\"MaxPlayers\" BETWEEN 1 AND 700"));
            e.Property(x => x.Genre).HasMaxLength(40);
            e.Property(x => x.RootPlaceId).HasDefaultValueSql("nextval('place_ids')");
            e.HasIndex(x => x.RootPlaceId).IsUnique();
            e.Property(x => x.Name).HasMaxLength(50);
            e.Property(x => x.Description).HasMaxLength(1000);
            e.HasIndex(x => new { x.CreatorType, x.CreatorTargetId });
            e.HasIndex(x => new { x.IsPublic, x.Visits });
        });
        m.Entity<ExperienceVote>(e =>
        {
            e.ToTable("experience_votes");
            e.HasKey(x => new { x.ExperienceId, x.UserId });
            e.HasOne<Experience>().WithMany().HasForeignKey(x => x.ExperienceId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<ExperiencePlay>(e =>
        {
            e.ToTable("experience_plays", t => t.HasCheckConstraint("ck_play_seconds", "\"SecondsPlayed\" >= 0"));
            e.HasKey(x => new { x.UserId, x.ExperienceId });
            e.HasIndex(x => new { x.UserId, x.LastPlayedAt });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Experience>().WithMany().HasForeignKey(x => x.ExperienceId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<Conversation>(e =>
        {
            e.ToTable("conversations");
            e.Property(x => x.Name).HasMaxLength(150);
            e.HasIndex(x => x.OneToOneKey).IsUnique();
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedBy).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<ConversationParticipant>(e =>
        {
            e.ToTable("conversation_participants");
            e.HasKey(x => new { x.ConversationId, x.UserId });
            e.HasIndex(x => x.UserId);
            e.HasOne<Conversation>().WithMany().HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<ChatMessage>(e =>
        {
            e.ToTable("chat_messages", t => t.HasCheckConstraint("ck_chat_content", "length(\"Content\") BETWEEN 1 AND 500"));
            e.HasIndex(x => new { x.ConversationId, x.CreatedAt });
            e.HasOne<Conversation>().WithMany().HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.SenderUserId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<UserSocialLink>(e =>
        {
            e.ToTable("user_social_links");
            e.HasKey(x => new { x.UserId, x.Network });
            e.Property(x => x.Url).HasMaxLength(200);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<UserAvatar>(e =>
        {
            e.ToTable("user_avatars");
            e.HasKey(x => x.UserId);
            e.HasOne<User>().WithOne().HasForeignKey<UserAvatar>(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.AvatarType).HasMaxLength(4);
        });
        m.Entity<ProfileShowcaseItem>(e =>
        {
            e.ToTable("profile_showcase");
            e.HasKey(x => new { x.UserId, x.CatalogItemId });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<CatalogItem>().WithMany().HasForeignKey(x => x.CatalogItemId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<UserWornItem>(e =>
        {
            e.ToTable("user_worn_items");
            e.HasKey(x => new { x.UserId, x.CatalogItemId });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Item).WithMany().HasForeignKey(x => x.CatalogItemId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<ItemFavorite>(e =>
        {
            e.ToTable("item_favorites");
            e.HasKey(x => new { x.UserId, x.CatalogItemId });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<CatalogItem>().WithMany().HasForeignKey(x => x.CatalogItemId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<UgcSubmission>(e =>
        {
            e.ToTable("ugc_submissions");
            e.Property(x => x.Method).HasMaxLength(10);
            e.Property(x => x.Name).HasMaxLength(60);
            e.Property(x => x.FileName).HasMaxLength(80);
            e.HasIndex(x => new { x.Status, x.CreatedAt });
            e.HasIndex(x => x.UserId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<GameMedia>(e =>
        {
            e.ToTable("game_media");
            e.Property(x => x.FileName).HasMaxLength(80);
            e.Property(x => x.ContentType).HasMaxLength(40);
            e.Property(x => x.VideoId).HasMaxLength(20);
            e.Property(x => x.Title).HasMaxLength(100);
            e.HasIndex(x => x.FileName).IsUnique();
            e.HasIndex(x => new { x.ExperienceId, x.Position });
            e.HasOne<Experience>().WithMany().HasForeignKey(x => x.ExperienceId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<GroupImage>(e =>
        {
            e.ToTable("group_images");
            e.Property(x => x.FileName).HasMaxLength(80);
            e.Property(x => x.ContentType).HasMaxLength(40);
            e.HasIndex(x => x.FileName).IsUnique();
            e.HasIndex(x => new { x.GroupId, x.Kind, x.Status });
            e.HasOne<Group>().WithMany().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UploadedByUserId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<ExperienceFavorite>(e =>
        {
            e.ToTable("experience_favorites");
            e.HasKey(x => new { x.UserId, x.ExperienceId });
            e.HasIndex(x => x.ExperienceId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Experience>().WithMany().HasForeignKey(x => x.ExperienceId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<ExperienceFollow>(e =>
        {
            e.ToTable("experience_follows");
            e.HasKey(x => new { x.UserId, x.ExperienceId });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Experience>().WithMany().HasForeignKey(x => x.ExperienceId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<UserAlias>(e =>
        {
            e.ToTable("user_aliases");
            e.HasKey(x => new { x.OwnerUserId, x.TargetUserId });
            e.Property(x => x.Tag).HasMaxLength(20);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.OwnerUserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.TargetUserId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
