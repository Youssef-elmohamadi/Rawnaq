-- Rawnaq Staging bootstrap for db86330 on MariaDB 10.11.
-- Run the whole file in one connection with the site stopped.
-- Generated from the fifteen EF Core migrations through AiProcessing.
-- An incomplete application requires inspection and restoration before retry.
SET NAMES utf8mb4;
SET @rawnaq_wallet_lock = NULL, @rawnaq_wallet_install = 0;
DELIMITER //
BEGIN NOT ATOMIC
    DECLARE initialization_lock VARCHAR(64);
    DECLARE lock_acquired INT DEFAULT 0;
    DECLARE EXIT HANDLER FOR SQLEXCEPTION
    BEGIN
        ROLLBACK;
        IF lock_acquired = 1 THEN
            DO RELEASE_LOCK(initialization_lock);
        END IF;
        RESIGNAL;
    END;

    IF NOT (DATABASE() <=> 'db86330') OR VERSION() NOT LIKE '10.11.%-MariaDB%' THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Select db86330 on MariaDB 10.11.';
    END IF;
    IF @@default_storage_engine <> 'InnoDB' THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Rawnaq requires InnoDB.';
    END IF;

    SET initialization_lock = CONCAT('rawnaq-init:', LEFT(UPPER(SHA2(UPPER(DATABASE()), 256)), 48));
    SET lock_acquired = COALESCE(GET_LOCK(initialization_lock, 10), 0);
    IF lock_acquired <> 1 THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Could not obtain the Rawnaq database initialization lock.';
    END IF;

    IF NOT EXISTS (SELECT 1 FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE()) THEN
        CREATE TABLE IF NOT EXISTS `__EFMigrationsHistory` (
            `MigrationId` varchar(150) CHARACTER SET utf8mb4 NOT NULL,
            `ProductVersion` varchar(32) CHARACTER SET utf8mb4 NOT NULL,
            CONSTRAINT `PK___EFMigrationsHistory` PRIMARY KEY (`MigrationId`)
        ) CHARACTER SET=utf8mb4;

        START TRANSACTION;
        ALTER DATABASE CHARACTER SET utf8mb4;

        CREATE TABLE `Accounts` (
            `Id` bigint NOT NULL AUTO_INCREMENT,
            `IsActive` tinyint(1) NOT NULL,
            `CreatedAtUtc` datetime(6) NOT NULL,
            CONSTRAINT `PK_Accounts` PRIMARY KEY (`Id`)
        ) CHARACTER SET=utf8mb4;

        CREATE TABLE `AspNetRoles` (
            `Id` bigint NOT NULL AUTO_INCREMENT,
            `Name` varchar(256) NULL,
            `NormalizedName` varchar(256) NULL,
            `ConcurrencyStamp` longtext NULL,
            CONSTRAINT `PK_AspNetRoles` PRIMARY KEY (`Id`)
        ) CHARACTER SET=utf8mb4;

        CREATE TABLE `AspNetUsers` (
            `Id` bigint NOT NULL AUTO_INCREMENT,
            `Kind` int NOT NULL,
            `AccountId` bigint NULL,
            `DisplayName` varchar(160) NOT NULL,
            `Locale` varchar(16) NOT NULL,
            `Theme` varchar(16) NOT NULL,
            `OnboardingCompletedAtUtc` datetime(6) NULL,
            `IsActive` tinyint(1) NOT NULL,
            `UserName` varchar(256) NULL,
            `NormalizedUserName` varchar(256) NULL,
            `Email` varchar(256) NOT NULL,
            `NormalizedEmail` varchar(256) NOT NULL,
            `EmailConfirmed` tinyint(1) NOT NULL,
            `PasswordHash` longtext NULL,
            `SecurityStamp` longtext NULL,
            `ConcurrencyStamp` longtext NULL,
            `PhoneNumber` longtext NULL,
            `PhoneNumberConfirmed` tinyint(1) NOT NULL,
            `TwoFactorEnabled` tinyint(1) NOT NULL,
            `LockoutEnd` datetime NULL,
            `LockoutEnabled` tinyint(1) NOT NULL,
            `AccessFailedCount` int NOT NULL,
            CONSTRAINT `PK_AspNetUsers` PRIMARY KEY (`Id`),
            CONSTRAINT `CK_AspNetUsers_AccountKind` CHECK ((Kind = 1 AND AccountId IS NOT NULL) OR (Kind = 2 AND AccountId IS NULL)),
            CONSTRAINT `FK_AspNetUsers_Accounts_AccountId` FOREIGN KEY (`AccountId`) REFERENCES `Accounts` (`Id`) ON DELETE RESTRICT
        ) CHARACTER SET=utf8mb4;

        CREATE TABLE `AspNetRoleClaims` (
            `Id` int NOT NULL AUTO_INCREMENT,
            `RoleId` bigint NOT NULL,
            `ClaimType` longtext NULL,
            `ClaimValue` longtext NULL,
            CONSTRAINT `PK_AspNetRoleClaims` PRIMARY KEY (`Id`),
            CONSTRAINT `FK_AspNetRoleClaims_AspNetRoles_RoleId` FOREIGN KEY (`RoleId`) REFERENCES `AspNetRoles` (`Id`) ON DELETE CASCADE
        ) CHARACTER SET=utf8mb4;

        CREATE TABLE `AspNetUserClaims` (
            `Id` int NOT NULL AUTO_INCREMENT,
            `UserId` bigint NOT NULL,
            `ClaimType` longtext NULL,
            `ClaimValue` longtext NULL,
            CONSTRAINT `PK_AspNetUserClaims` PRIMARY KEY (`Id`),
            CONSTRAINT `FK_AspNetUserClaims_AspNetUsers_UserId` FOREIGN KEY (`UserId`) REFERENCES `AspNetUsers` (`Id`) ON DELETE CASCADE
        ) CHARACTER SET=utf8mb4;

        CREATE TABLE `AspNetUserLogins` (
            `LoginProvider` varchar(128) NOT NULL,
            `ProviderKey` varchar(128) NOT NULL,
            `ProviderDisplayName` longtext NULL,
            `UserId` bigint NOT NULL,
            CONSTRAINT `PK_AspNetUserLogins` PRIMARY KEY (`LoginProvider`, `ProviderKey`),
            CONSTRAINT `FK_AspNetUserLogins_AspNetUsers_UserId` FOREIGN KEY (`UserId`) REFERENCES `AspNetUsers` (`Id`) ON DELETE CASCADE
        ) CHARACTER SET=utf8mb4;

        CREATE TABLE `AspNetUserRoles` (
            `UserId` bigint NOT NULL,
            `RoleId` bigint NOT NULL,
            CONSTRAINT `PK_AspNetUserRoles` PRIMARY KEY (`UserId`, `RoleId`),
            CONSTRAINT `FK_AspNetUserRoles_AspNetRoles_RoleId` FOREIGN KEY (`RoleId`) REFERENCES `AspNetRoles` (`Id`) ON DELETE CASCADE,
            CONSTRAINT `FK_AspNetUserRoles_AspNetUsers_UserId` FOREIGN KEY (`UserId`) REFERENCES `AspNetUsers` (`Id`) ON DELETE CASCADE
        ) CHARACTER SET=utf8mb4;

        CREATE TABLE `AspNetUserTokens` (
            `UserId` bigint NOT NULL,
            `LoginProvider` varchar(128) NOT NULL,
            `Name` varchar(128) NOT NULL,
            `Value` longtext NULL,
            CONSTRAINT `PK_AspNetUserTokens` PRIMARY KEY (`UserId`, `LoginProvider`, `Name`),
            CONSTRAINT `FK_AspNetUserTokens_AspNetUsers_UserId` FOREIGN KEY (`UserId`) REFERENCES `AspNetUsers` (`Id`) ON DELETE CASCADE
        ) CHARACTER SET=utf8mb4;

        CREATE INDEX `IX_AspNetRoleClaims_RoleId` ON `AspNetRoleClaims` (`RoleId`);

        CREATE UNIQUE INDEX `RoleNameIndex` ON `AspNetRoles` (`NormalizedName`);

        CREATE INDEX `IX_AspNetUserClaims_UserId` ON `AspNetUserClaims` (`UserId`);

        CREATE INDEX `IX_AspNetUserLogins_UserId` ON `AspNetUserLogins` (`UserId`);

        CREATE INDEX `IX_AspNetUserRoles_RoleId` ON `AspNetUserRoles` (`RoleId`);

        CREATE UNIQUE INDEX `EmailIndex` ON `AspNetUsers` (`NormalizedEmail`);

        CREATE INDEX `IX_AspNetUsers_AccountId` ON `AspNetUsers` (`AccountId`);

        CREATE UNIQUE INDEX `UserNameIndex` ON `AspNetUsers` (`NormalizedUserName`);

        INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
        VALUES ('20261208013436_InitialIdentity', '10.0.15');

        COMMIT;

        START TRANSACTION;
        CREATE TABLE `RegistrationConsents` (
            `UserId` bigint NOT NULL,
            `TermsVersion` varchar(64) NOT NULL,
            `PrivacyVersion` varchar(64) NOT NULL,
            `AcceptedAtUtc` datetime(6) NOT NULL,
            CONSTRAINT `PK_RegistrationConsents` PRIMARY KEY (`UserId`),
            CONSTRAINT `FK_RegistrationConsents_AspNetUsers_UserId` FOREIGN KEY (`UserId`) REFERENCES `AspNetUsers` (`Id`) ON DELETE CASCADE
        ) CHARACTER SET=utf8mb4;

        CREATE TABLE `VerificationOutbox` (
            `Id` bigint NOT NULL AUTO_INCREMENT,
            `UserId` bigint NOT NULL,
            `RequestedAtUtc` datetime(6) NOT NULL,
            `SentAtUtc` datetime(6) NULL,
            CONSTRAINT `PK_VerificationOutbox` PRIMARY KEY (`Id`),
            CONSTRAINT `FK_VerificationOutbox_AspNetUsers_UserId` FOREIGN KEY (`UserId`) REFERENCES `AspNetUsers` (`Id`) ON DELETE CASCADE
        ) CHARACTER SET=utf8mb4;

        CREATE INDEX `IX_VerificationOutbox_UserId_RequestedAtUtc` ON `VerificationOutbox` (`UserId`, `RequestedAtUtc`);

        INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
        VALUES ('20261208024221_RegistrationAndEmailVerification', '10.0.15');

        COMMIT;

        START TRANSACTION;
        CREATE TABLE `AccountSessions` (
            `Id` char(36) NOT NULL,
            `SecretHash` char(64) NOT NULL,
            `UserId` bigint NOT NULL,
            `CreatedAtUtc` datetime(6) NOT NULL,
            `LastActiveAtUtc` datetime(6) NOT NULL,
            `ExpiresAtUtc` datetime(6) NOT NULL,
            `RevokedAtUtc` datetime(6) NULL,
            `Device` varchar(12) NOT NULL,
            `Browser` varchar(12) NOT NULL,
            CONSTRAINT `PK_AccountSessions` PRIMARY KEY (`Id`),
            CONSTRAINT `FK_AccountSessions_AspNetUsers_UserId` FOREIGN KEY (`UserId`) REFERENCES `AspNetUsers` (`Id`) ON DELETE CASCADE
        ) CHARACTER SET=utf8mb4;

        CREATE UNIQUE INDEX `IX_AccountSessions_SecretHash` ON `AccountSessions` (`SecretHash`);

        CREATE INDEX `IX_AccountSessions_UserId_CreatedAtUtc` ON `AccountSessions` (`UserId`, `CreatedAtUtc`);

        INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
        VALUES ('20261208040630_ServerAccountSessions', '10.0.15');

        COMMIT;

        START TRANSACTION;
        CREATE TABLE `PasswordRecoveryRequests` (
            `Id` bigint NOT NULL AUTO_INCREMENT,
            `UserId` bigint NOT NULL,
            `Digest` char(64) NOT NULL,
            `SecurityStamp` varchar(128) NOT NULL,
            `RequestedAtUtc` datetime(6) NOT NULL,
            `ExpiresAtUtc` datetime(6) NOT NULL,
            `ClosedAtUtc` datetime(6) NULL,
            CONSTRAINT `PK_PasswordRecoveryRequests` PRIMARY KEY (`Id`),
            CONSTRAINT `FK_PasswordRecoveryRequests_AspNetUsers_UserId` FOREIGN KEY (`UserId`) REFERENCES `AspNetUsers` (`Id`) ON DELETE CASCADE
        ) CHARACTER SET=utf8mb4;

        CREATE UNIQUE INDEX `IX_PasswordRecoveryRequests_Digest` ON `PasswordRecoveryRequests` (`Digest`);

        CREATE INDEX `IX_PasswordRecoveryRequests_UserId_RequestedAtUtc` ON `PasswordRecoveryRequests` (`UserId`, `RequestedAtUtc`);

        INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
        VALUES ('20261208042838_PasswordRecovery', '10.0.15');

        COMMIT;

        START TRANSACTION;
        CREATE TABLE `PlatformSessionVerifications` (
            `SessionId` char(36) NOT NULL,
            `VerifiedAtUtc` datetime(6) NOT NULL,
            CONSTRAINT `PK_PlatformSessionVerifications` PRIMARY KEY (`SessionId`),
            CONSTRAINT `FK_PlatformSessionVerifications_AccountSessions_SessionId` FOREIGN KEY (`SessionId`) REFERENCES `AccountSessions` (`Id`) ON DELETE CASCADE
        ) CHARACTER SET=utf8mb4;

        CREATE TABLE `AuditLog` (
            `Id` bigint NOT NULL AUTO_INCREMENT,
            `AtUtc` datetime(6) NOT NULL,
            `ActorId` bigint NULL,
            `TargetId` bigint NOT NULL,
            `Action` varchar(32) NOT NULL,
            `Before` varchar(120) NULL,
            `After` varchar(120) NULL,
            `Reason` varchar(200) NOT NULL,
            `CorrelationId` varchar(64) NOT NULL,
            CONSTRAINT `PK_AuditLog` PRIMARY KEY (`Id`)
        ) CHARACTER SET=utf8mb4;

        CREATE TABLE `PlatformAccessGuards` (
            `Id` int NOT NULL,
            `Initialized` tinyint(1) NOT NULL,
            CONSTRAINT `PK_PlatformAccessGuards` PRIMARY KEY (`Id`)
        ) CHARACTER SET=utf8mb4;

        CREATE TABLE `PlatformPermissions` (
            `Code` varchar(100) NOT NULL,
            CONSTRAINT `PK_PlatformPermissions` PRIMARY KEY (`Code`)
        ) CHARACTER SET=utf8mb4;

        CREATE TABLE `PlatformRolePermissions` (
            `RoleId` bigint NOT NULL,
            `Code` varchar(100) NOT NULL,
            CONSTRAINT `PK_PlatformRolePermissions` PRIMARY KEY (`RoleId`, `Code`),
            CONSTRAINT `FK_PlatformRolePermissions_AspNetRoles_RoleId` FOREIGN KEY (`RoleId`) REFERENCES `AspNetRoles` (`Id`) ON DELETE CASCADE,
            CONSTRAINT `FK_PlatformRolePermissions_PlatformPermissions_Code` FOREIGN KEY (`Code`) REFERENCES `PlatformPermissions` (`Code`) ON DELETE CASCADE
        ) CHARACTER SET=utf8mb4;

        CREATE TABLE `PlatformUserPermissions` (
            `UserId` bigint NOT NULL,
            `Code` varchar(100) NOT NULL,
            `Allowed` tinyint(1) NOT NULL,
            CONSTRAINT `PK_PlatformUserPermissions` PRIMARY KEY (`UserId`, `Code`),
            CONSTRAINT `FK_PlatformUserPermissions_AspNetUsers_UserId` FOREIGN KEY (`UserId`) REFERENCES `AspNetUsers` (`Id`) ON DELETE CASCADE,
            CONSTRAINT `FK_PlatformUserPermissions_PlatformPermissions_Code` FOREIGN KEY (`Code`) REFERENCES `PlatformPermissions` (`Code`) ON DELETE CASCADE
        ) CHARACTER SET=utf8mb4;

        CREATE INDEX `IX_AuditLog_ActorId_AtUtc` ON `AuditLog` (`ActorId`, `AtUtc`);

        CREATE INDEX `IX_AuditLog_AtUtc_Id` ON `AuditLog` (`AtUtc`, `Id`);

        CREATE INDEX `IX_AuditLog_TargetId_AtUtc` ON `AuditLog` (`TargetId`, `AtUtc`);

        CREATE INDEX `IX_PlatformRolePermissions_Code` ON `PlatformRolePermissions` (`Code`);

        CREATE INDEX `IX_PlatformUserPermissions_Code` ON `PlatformUserPermissions` (`Code`);

        INSERT INTO `PlatformAccessGuards` (`Id`, `Initialized`)
        VALUES (1, FALSE);

        INSERT INTO AspNetRoles (Name, NormalizedName, ConcurrencyStamp)
        SELECT 'Super Admin', 'SUPER ADMIN', 'Rawnaq:RolesPermissionsAndAudit'
        WHERE NOT EXISTS (SELECT 1 FROM AspNetRoles WHERE NormalizedName = 'SUPER ADMIN');
        INSERT INTO AspNetRoles (Name, NormalizedName, ConcurrencyStamp)
        SELECT 'Finance', 'FINANCE', 'Rawnaq:RolesPermissionsAndAudit'
        WHERE NOT EXISTS (SELECT 1 FROM AspNetRoles WHERE NormalizedName = 'FINANCE');
        INSERT INTO AspNetRoles (Name, NormalizedName, ConcurrencyStamp)
        SELECT 'Support', 'SUPPORT', 'Rawnaq:RolesPermissionsAndAudit'
        WHERE NOT EXISTS (SELECT 1 FROM AspNetRoles WHERE NormalizedName = 'SUPPORT');
        INSERT INTO AspNetRoles (Name, NormalizedName, ConcurrencyStamp)
        SELECT 'Content Manager', 'CONTENT MANAGER', 'Rawnaq:RolesPermissionsAndAudit'
        WHERE NOT EXISTS (SELECT 1 FROM AspNetRoles WHERE NormalizedName = 'CONTENT MANAGER');
        INSERT INTO AspNetRoles (Name, NormalizedName, ConcurrencyStamp)
        SELECT 'Operations', 'OPERATIONS', 'Rawnaq:RolesPermissionsAndAudit'
        WHERE NOT EXISTS (SELECT 1 FROM AspNetRoles WHERE NormalizedName = 'OPERATIONS');
        INSERT INTO PlatformPermissions (Code) VALUES
        ('Platform.Home'),
        ('Platform.Staff.Manage'),
        ('Platform.Audit.Read'),
        ('Platform.Credits.Adjust'),
        ('Platform.Settings.Manage'),
        ('Platform.Payments.Evidence.Read'),
        ('Platform.Payments.Approve'),
        ('Platform.Credits.Read'),
        ('Platform.Packages.Read'),
        ('Platform.Packages.Write'),
        ('Platform.Coupons.Read'),
        ('Platform.Coupons.Write'),
        ('Platform.Finance.Reports.Read'),
        ('Platform.Finance.Reports.Export'),
        ('Platform.Support.Assigned.Read'),
        ('Platform.Support.Assigned.Write'),
        ('Platform.Support.CaseAsset.Read'),
        ('Platform.Content.Read'),
        ('Platform.Content.Write'),
        ('Platform.Content.Publish'),
        ('Platform.Jobs.Read'),
        ('Platform.Jobs.Retry'),
        ('Platform.Providers.Health.Read');
        INSERT INTO PlatformRolePermissions (RoleId, Code)
        SELECT platformRole.Id, permission.Code FROM AspNetRoles platformRole CROSS JOIN PlatformPermissions permission
        WHERE platformRole.NormalizedName = 'SUPER ADMIN';
        INSERT INTO PlatformRolePermissions (RoleId, Code)
        SELECT platformRole.Id, permission.Code FROM AspNetRoles platformRole CROSS JOIN PlatformPermissions permission
        WHERE platformRole.NormalizedName = 'FINANCE'
          AND permission.Code IN ('Platform.Home', 'Platform.Payments.Evidence.Read', 'Platform.Payments.Approve', 'Platform.Credits.Read', 'Platform.Packages.Read', 'Platform.Packages.Write', 'Platform.Coupons.Read', 'Platform.Coupons.Write', 'Platform.Finance.Reports.Read', 'Platform.Finance.Reports.Export');
        INSERT INTO PlatformRolePermissions (RoleId, Code)
        SELECT platformRole.Id, permission.Code FROM AspNetRoles platformRole CROSS JOIN PlatformPermissions permission
        WHERE platformRole.NormalizedName = 'SUPPORT'
          AND permission.Code IN ('Platform.Home', 'Platform.Support.Assigned.Read', 'Platform.Support.Assigned.Write', 'Platform.Support.CaseAsset.Read');
        INSERT INTO PlatformRolePermissions (RoleId, Code)
        SELECT platformRole.Id, permission.Code FROM AspNetRoles platformRole CROSS JOIN PlatformPermissions permission
        WHERE platformRole.NormalizedName = 'CONTENT MANAGER'
          AND permission.Code IN ('Platform.Home', 'Platform.Content.Read', 'Platform.Content.Write', 'Platform.Content.Publish');
        INSERT INTO PlatformRolePermissions (RoleId, Code)
        SELECT platformRole.Id, permission.Code FROM AspNetRoles platformRole CROSS JOIN PlatformPermissions permission
        WHERE platformRole.NormalizedName = 'OPERATIONS'
          AND permission.Code IN ('Platform.Home', 'Platform.Jobs.Read', 'Platform.Jobs.Retry', 'Platform.Providers.Health.Read');

        INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
        VALUES ('20261208071742_RolesPermissionsAndAudit', '10.0.15');

        COMMIT;

        START TRANSACTION;
        DROP TEMPORARY TABLE IF EXISTS RawnaqOwnerPreflight;
        CREATE TEMPORARY TABLE RawnaqOwnerPreflight (
            Passed INT NOT NULL,
            CONSTRAINT CK_Rawnaq_Unambiguous_Legacy_Owner CHECK (Passed = 1)
        );
        INSERT INTO RawnaqOwnerPreflight (Passed)
        SELECT CASE WHEN EXISTS (
            SELECT account.Id FROM Accounts account
            LEFT JOIN AspNetUsers merchant ON merchant.AccountId = account.Id AND merchant.Kind = 1
            GROUP BY account.Id HAVING COUNT(merchant.Id) <> 1
        ) THEN 0 ELSE 1 END;
        DROP TEMPORARY TABLE RawnaqOwnerPreflight;

        CREATE TABLE `MerchantMemberships` (
            `AccountId` bigint NOT NULL,
            `UserId` bigint NOT NULL,
            `Role` int NOT NULL,
            `IsActive` tinyint(1) NOT NULL,
            `Purchase` tinyint(1) NOT NULL,
            `Consume` tinyint(1) NOT NULL,
            `Version` bigint NOT NULL,
            `JoinedAtUtc` datetime(6) NOT NULL,
            CONSTRAINT `PK_MerchantMemberships` PRIMARY KEY (`AccountId`, `UserId`),
            CONSTRAINT `CK_MerchantMembership_Role` CHECK (Role BETWEEN 1 AND 5),
            CONSTRAINT `FK_MerchantMemberships_Accounts_AccountId` FOREIGN KEY (`AccountId`) REFERENCES `Accounts` (`Id`) ON DELETE RESTRICT,
            CONSTRAINT `FK_MerchantMemberships_AspNetUsers_UserId` FOREIGN KEY (`UserId`) REFERENCES `AspNetUsers` (`Id`) ON DELETE CASCADE
        ) CHARACTER SET=utf8mb4;

        CREATE TABLE `MerchantTeamAudit` (
            `Id` bigint NOT NULL AUTO_INCREMENT,
            `AccountId` bigint NOT NULL,
            `ActorId` bigint NOT NULL,
            `TargetId` bigint NULL,
            `InvitationId` bigint NULL,
            `Action` varchar(32) NOT NULL,
            `AtUtc` datetime(6) NOT NULL,
            CONSTRAINT `PK_MerchantTeamAudit` PRIMARY KEY (`Id`),
            CONSTRAINT `FK_MerchantTeamAudit_Accounts_AccountId` FOREIGN KEY (`AccountId`) REFERENCES `Accounts` (`Id`) ON DELETE RESTRICT
        ) CHARACTER SET=utf8mb4;

        CREATE TABLE `MerchantInvitations` (
            `Id` bigint NOT NULL AUTO_INCREMENT,
            `AccountId` bigint NOT NULL,
            `IssuerId` bigint NOT NULL,
            `Address` varchar(256) NOT NULL,
            `NormalizedAddress` varchar(256) NOT NULL,
            `Role` int NOT NULL,
            `Digest` char(64) NOT NULL,
            `SentAtUtc` datetime(6) NOT NULL,
            `ExpiresAtUtc` datetime(6) NOT NULL,
            `ClosedAtUtc` datetime(6) NULL,
            CONSTRAINT `PK_MerchantInvitations` PRIMARY KEY (`Id`),
            CONSTRAINT `FK_MerchantInvitations_Accounts_AccountId` FOREIGN KEY (`AccountId`) REFERENCES `Accounts` (`Id`) ON DELETE RESTRICT,
            CONSTRAINT `FK_MerchantInvitations_MerchantMemberships_AccountId_IssuerId` FOREIGN KEY (`AccountId`, `IssuerId`) REFERENCES `MerchantMemberships` (`AccountId`, `UserId`) ON DELETE RESTRICT
        ) CHARACTER SET=utf8mb4;

        CREATE INDEX `IX_MerchantInvitations_AccountId_IssuerId` ON `MerchantInvitations` (`AccountId`, `IssuerId`);

        CREATE INDEX `IX_MerchantInvitations_AccountId_NormalizedAddress` ON `MerchantInvitations` (`AccountId`, `NormalizedAddress`);

        CREATE UNIQUE INDEX `IX_MerchantInvitations_Digest` ON `MerchantInvitations` (`Digest`);

        CREATE INDEX `IX_MerchantMemberships_UserId_IsActive` ON `MerchantMemberships` (`UserId`, `IsActive`);

        CREATE INDEX `IX_MerchantTeamAudit_AccountId_AtUtc` ON `MerchantTeamAudit` (`AccountId`, `AtUtc`);

        INSERT INTO MerchantMemberships (AccountId, UserId, Role, IsActive, Purchase, Consume, Version, JoinedAtUtc)
        SELECT merchant.AccountId, merchant.Id, 1, 1, 0, 0, 1, account.CreatedAtUtc
        FROM AspNetUsers merchant INNER JOIN Accounts account ON account.Id = merchant.AccountId
        WHERE merchant.Kind = 1;

        INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
        VALUES ('20261208171512_MerchantTeamMemberships', '10.0.15');

        COMMIT;

        START TRANSACTION;
        CREATE TABLE `MerchantInvitationDeliveries` (
            `InvitationId` bigint NOT NULL,
            `Digest` char(64) NOT NULL,
            `ProtectedLink` longtext NOT NULL,
            `Locale` varchar(16) NOT NULL,
            `AvailableAtUtc` datetime(6) NOT NULL,
            `LeaseUntilUtc` datetime(6) NULL,
            `LeaseId` char(36) NULL,
            `Attempts` int NOT NULL,
            CONSTRAINT `PK_MerchantInvitationDeliveries` PRIMARY KEY (`InvitationId`),
            CONSTRAINT `FK_MerchantInvitationDeliveries_MerchantInvitations_InvitationId` FOREIGN KEY (`InvitationId`) REFERENCES `MerchantInvitations` (`Id`) ON DELETE CASCADE
        ) CHARACTER SET=utf8mb4;

        CREATE INDEX `IX_MerchantInvitationDeliveries_AvailableAtUtc_LeaseUntilUtc` ON `MerchantInvitationDeliveries` (`AvailableAtUtc`, `LeaseUntilUtc`);

        INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
        VALUES ('20261208174530_MerchantInvitationOutbox', '10.0.15');

        COMMIT;

        START TRANSACTION;
        DROP TEMPORARY TABLE IF EXISTS RawnaqCutoverGuard;
        CREATE TEMPORARY TABLE RawnaqCutoverGuard (
            Passed INT NOT NULL,
            CONSTRAINT CK_Rawnaq_Cutover_Preserves_Ownership CHECK (Passed = 1)
        );
        INSERT INTO RawnaqCutoverGuard (Passed)
        SELECT CASE WHEN EXISTS (
            SELECT a.Id FROM Accounts a
            LEFT JOIN MerchantMemberships m ON m.AccountId=a.Id AND m.Role=1 AND m.IsActive=1
            GROUP BY a.Id HAVING COUNT(m.UserId)<>1
        ) OR EXISTS (
            SELECT 1 FROM AspNetUsers u WHERE u.Kind=1 AND NOT EXISTS (
                SELECT 1 FROM MerchantMemberships m WHERE m.AccountId=u.AccountId AND m.UserId=u.Id
            )
        ) OR EXISTS (
            SELECT 1 FROM MerchantMemberships m JOIN AspNetUsers u ON u.Id=m.UserId WHERE u.Kind<>1
        ) THEN 0 ELSE 1 END;
        DROP TEMPORARY TABLE RawnaqCutoverGuard;

        ALTER TABLE AspNetUsers
            DROP FOREIGN KEY FK_AspNetUsers_Accounts_AccountId,
            DROP INDEX IX_AspNetUsers_AccountId,
            DROP CONSTRAINT CK_AspNetUsers_AccountKind,
            DROP COLUMN AccountId,
            ADD CONSTRAINT CK_AspNetUsers_Kind CHECK (Kind IN (1, 2));

        INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
        VALUES ('20261208174858_MerchantTenantMembershipCutover', '10.0.15');

        COMMIT;

        START TRANSACTION;
        CREATE TABLE `StaffAuthenticatorEnrollments` (
            `UserId` bigint NOT NULL,
            `Digest` char(64) NOT NULL,
            `ExpiresAtUtc` datetime(6) NOT NULL,
            CONSTRAINT `PK_StaffAuthenticatorEnrollments` PRIMARY KEY (`UserId`),
            CONSTRAINT `FK_StaffAuthenticatorEnrollments_AspNetUsers_UserId` FOREIGN KEY (`UserId`) REFERENCES `AspNetUsers` (`Id`) ON DELETE CASCADE
        ) CHARACTER SET=utf8mb4;

        CREATE TABLE `TwoFactorAudit` (
            `Id` bigint NOT NULL AUTO_INCREMENT,
            `UserId` bigint NOT NULL,
            `ActorId` bigint NOT NULL,
            `Action` varchar(32) NOT NULL,
            `AtUtc` datetime(6) NOT NULL,
            CONSTRAINT `PK_TwoFactorAudit` PRIMARY KEY (`Id`)
        ) CHARACTER SET=utf8mb4;

        CREATE TABLE `TwoFactorProofs` (
            `UserId` bigint NOT NULL,
            `Digest` char(64) NOT NULL,
            `AcceptedAtUtc` datetime(6) NOT NULL,
            CONSTRAINT `PK_TwoFactorProofs` PRIMARY KEY (`UserId`, `Digest`),
            CONSTRAINT `FK_TwoFactorProofs_AspNetUsers_UserId` FOREIGN KEY (`UserId`) REFERENCES `AspNetUsers` (`Id`) ON DELETE CASCADE
        ) CHARACTER SET=utf8mb4;

        CREATE TABLE `TwoFactorRecoveryCodes` (
            `UserId` bigint NOT NULL,
            `Digest` char(64) NOT NULL,
            CONSTRAINT `PK_TwoFactorRecoveryCodes` PRIMARY KEY (`UserId`, `Digest`),
            CONSTRAINT `FK_TwoFactorRecoveryCodes_AspNetUsers_UserId` FOREIGN KEY (`UserId`) REFERENCES `AspNetUsers` (`Id`) ON DELETE CASCADE
        ) CHARACTER SET=utf8mb4;

        CREATE INDEX `IX_TwoFactorAudit_UserId_AtUtc` ON `TwoFactorAudit` (`UserId`, `AtUtc`);

        INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
        VALUES ('20261208185710_TwoFactorAuthentication', '10.0.15');

        COMMIT;

        START TRANSACTION;
        ALTER TABLE `Accounts` ADD `DisplayName` varchar(160) NOT NULL DEFAULT '';

        CREATE TABLE `AccountDeletionRequests` (
            `Target` varchar(32) NOT NULL,
            `RequestedBy` bigint NOT NULL,
            `RequestedAtUtc` datetime(6) NOT NULL,
            `ExecuteAfterUtc` datetime(6) NOT NULL,
            CONSTRAINT `PK_AccountDeletionRequests` PRIMARY KEY (`Target`)
        ) CHARACTER SET=utf8mb4;

        CREATE TABLE `AccountEmailDeliveries` (
            `Id` char(64) NOT NULL,
            `ProtectedPayload` longtext NOT NULL,
            `RequestDigest` char(64) NULL,
            `Attempts` int NOT NULL,
            `AvailableAtUtc` datetime(6) NOT NULL,
            `LeaseId` char(36) NULL,
            `LeaseUntilUtc` datetime(6) NULL,
            CONSTRAINT `PK_AccountEmailDeliveries` PRIMARY KEY (`Id`)
        ) CHARACTER SET=utf8mb4;

        CREATE TABLE `EmailChangeRequests` (
            `UserId` bigint NOT NULL,
            `Address` varchar(256) NOT NULL,
            `Digest` char(64) NOT NULL,
            `SecurityStamp` varchar(128) NOT NULL,
            `RequestedAtUtc` datetime(6) NOT NULL,
            `ExpiresAtUtc` datetime(6) NOT NULL,
            CONSTRAINT `PK_EmailChangeRequests` PRIMARY KEY (`UserId`),
            CONSTRAINT `FK_EmailChangeRequests_AspNetUsers_UserId` FOREIGN KEY (`UserId`) REFERENCES `AspNetUsers` (`Id`) ON DELETE CASCADE
        ) CHARACTER SET=utf8mb4;

        CREATE TABLE `UserNotificationPreferences` (
            `UserId` bigint NOT NULL,
            `Event` int NOT NULL,
            `Channel` int NOT NULL,
            `Enabled` tinyint(1) NOT NULL,
            CONSTRAINT `PK_UserNotificationPreferences` PRIMARY KEY (`UserId`, `Event`, `Channel`),
            CONSTRAINT `FK_UserNotificationPreferences_AspNetUsers_UserId` FOREIGN KEY (`UserId`) REFERENCES `AspNetUsers` (`Id`) ON DELETE CASCADE
        ) CHARACTER SET=utf8mb4;

        CREATE INDEX `IX_AccountDeletionRequests_ExecuteAfterUtc` ON `AccountDeletionRequests` (`ExecuteAfterUtc`);

        CREATE INDEX `IX_AccountEmailDeliveries_AvailableAtUtc_LeaseUntilUtc` ON `AccountEmailDeliveries` (`AvailableAtUtc`, `LeaseUntilUtc`);

        CREATE UNIQUE INDEX `IX_EmailChangeRequests_Digest` ON `EmailChangeRequests` (`Digest`);

        INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
        VALUES ('20261208195717_AccountSettingsAndDeletion', '10.0.15');

        COMMIT;

        START TRANSACTION;
        CREATE TABLE `IdentityAttemptWindows` (
            `Digest` char(64) NOT NULL,
            `Attempts` int NOT NULL,
            `ExpiresAtUtc` datetime(6) NOT NULL,
            CONSTRAINT `PK_IdentityAttemptWindows` PRIMARY KEY (`Digest`)
        ) CHARACTER SET=utf8mb4;

        CREATE INDEX `IX_IdentityAttemptWindows_ExpiresAtUtc` ON `IdentityAttemptWindows` (`ExpiresAtUtc`);

        ALTER TABLE `MerchantMemberships` ADD `Status` int NOT NULL DEFAULT 1;

        ALTER TABLE `AuditLog` ADD `EntityType` varchar(32) NOT NULL DEFAULT 'User';

        ALTER TABLE `AccountSessions` ADD `FailedVerifications` int NOT NULL DEFAULT 0;

        ALTER TABLE `MerchantMemberships` ADD CONSTRAINT `CK_MerchantMembership_Status` CHECK (Status IN (1, 2, 3));

        CREATE INDEX `IX_AuditLog_EntityType_TargetId_AtUtc` ON `AuditLog` (`EntityType`, `TargetId`, `AtUtc`);

        UPDATE MerchantMemberships m
        SET Status = CASE
            WHEN m.IsActive = 1 THEN 1
            WHEN (
                SELECT a.Action
                FROM MerchantTeamAudit a
                WHERE a.AccountId = m.AccountId
                  AND a.TargetId = m.UserId
                  AND a.Action IN ('Left', 'Removed', 'Accepted')
                ORDER BY a.AtUtc DESC, a.Id DESC
                LIMIT 1
            ) = 'Left' THEN 2
            ELSE 3
        END;

        UPDATE AuditLog
        SET EntityType = 'Account'
        WHERE Action IN ('TenantRenamed', 'TenantLeft', 'TenantDeletionRequested', 'TenantDeletionCancelled');

        INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
        VALUES ('20261208205720_SecurityAuditHardening', '10.0.15');

        COMMIT;
    ELSEIF NOT EXISTS (SELECT 1 FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = '__EFMigrationsHistory') THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Initial setup requires an empty database.';
    END IF;

    IF (SELECT GROUP_CONCAT(MigrationId ORDER BY MigrationId SEPARATOR '|') FROM __EFMigrationsHistory)
        <=> '20261208013436_InitialIdentity|20261208024221_RegistrationAndEmailVerification|20261208040630_ServerAccountSessions|20261208042838_PasswordRecovery|20261208071742_RolesPermissionsAndAudit|20261208171512_MerchantTeamMemberships|20261208174530_MerchantInvitationOutbox|20261208174858_MerchantTenantMembershipCutover|20261208185710_TwoFactorAuthentication|20261208195717_AccountSettingsAndDeletion|20261208205720_SecurityAuditHardening' THEN
        IF EXISTS (SELECT 1 FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'Stores') THEN
            SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Stores already exists without its migration record. Inspect and restore before retrying.';
        END IF;

        CREATE TABLE `Stores` (
            `Id` bigint NOT NULL AUTO_INCREMENT,
            `AccountId` bigint NOT NULL,
            `CreationKey` char(36) NOT NULL,
            `Version` char(36) NOT NULL,
            `Name` varchar(160) NOT NULL,
            `Website` varchar(500) NULL,
            `Platform` int NULL,
            `Category` varchar(120) NULL,
            `Description` varchar(1000) NULL,
            `LogoKey` varchar(32) NULL,
            `Archived` tinyint(1) NOT NULL,
            `CreatedAtUtc` datetime(6) NOT NULL,
            `UpdatedAtUtc` datetime(6) NOT NULL,
            `Profile_Audience` varchar(400) NULL,
            `Profile_Instructions` varchar(2000) NULL,
            `Profile_Language` int NULL,
            `Profile_PrimaryColor` varchar(7) NULL,
            `Profile_SecondaryColor` varchar(7) NULL,
            `Profile_Tone` int NULL,
            CONSTRAINT `PK_Stores` PRIMARY KEY (`Id`),
            CONSTRAINT `FK_Stores_Accounts_AccountId` FOREIGN KEY (`AccountId`) REFERENCES `Accounts` (`Id`) ON DELETE RESTRICT
        ) CHARACTER SET=utf8mb4;

        CREATE INDEX `IX_Stores_AccountId_Archived_UpdatedAtUtc_Id` ON `Stores` (`AccountId`, `Archived`, `UpdatedAtUtc`, `Id`);

        CREATE UNIQUE INDEX `IX_Stores_AccountId_CreationKey` ON `Stores` (`AccountId`, `CreationKey`);

        CREATE INDEX `IX_Stores_AccountId_Name_Id` ON `Stores` (`AccountId`, `Name`, `Id`);

        INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
        VALUES ('20261212214517_StoreManagement', '10.0.16');
        COMMIT;
    END IF;

    IF (SELECT GROUP_CONCAT(MigrationId ORDER BY MigrationId SEPARATOR '|') FROM __EFMigrationsHistory)
        <=> '20261208013436_InitialIdentity|20261208024221_RegistrationAndEmailVerification|20261208040630_ServerAccountSessions|20261208042838_PasswordRecovery|20261208071742_RolesPermissionsAndAudit|20261208171512_MerchantTeamMemberships|20261208174530_MerchantInvitationOutbox|20261208174858_MerchantTenantMembershipCutover|20261208185710_TwoFactorAuthentication|20261208195717_AccountSettingsAndDeletion|20261208205720_SecurityAuditHardening|20261212214517_StoreManagement' THEN
        IF EXISTS (
            SELECT 1 FROM information_schema.TABLES
            WHERE TABLE_SCHEMA = DATABASE()
                AND TABLE_NAME IN ('Projects', 'ProjectUploads', 'ProjectProducts', 'ProjectImages', 'ProjectMatchKeys')
        ) OR EXISTS (
            SELECT 1 FROM information_schema.STATISTICS
            WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'Stores' AND INDEX_NAME = 'AK_Stores_AccountId_Id'
        ) THEN
            SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Catalog schema exists without its migration record. Inspect and restore before retrying.';
        END IF;

        ALTER TABLE `Stores` ADD CONSTRAINT `AK_Stores_AccountId_Id` UNIQUE (`AccountId`, `Id`);

        CREATE TABLE `Projects` (
            `Id` bigint NOT NULL AUTO_INCREMENT,
            `AccountId` bigint NOT NULL,
            `StoreId` bigint NOT NULL,
            `CreatedBy` bigint NOT NULL,
            `CreationKey` char(36) NOT NULL,
            `Version` char(36) NOT NULL,
            `Name` varchar(160) NOT NULL,
            `Description` varchar(1000) NULL,
            `Enhancements` int NOT NULL,
            `Status` int NOT NULL,
            `ArchivedFrom` int NULL,
            `Step` int NOT NULL,
            `CreatedAtUtc` datetime(6) NOT NULL,
            `UpdatedAtUtc` datetime(6) NOT NULL,
            `ConfirmedAtUtc` datetime(6) NULL,
            `Brand_Audience` varchar(400) NULL,
            `Brand_Instructions` varchar(2000) NULL,
            `Brand_Language` int NULL,
            `Brand_PrimaryColor` varchar(7) NULL,
            `Brand_SecondaryColor` varchar(7) NULL,
            `Brand_Tone` int NULL,
            `Overrides_Audience` varchar(400) NULL,
            `Overrides_Instructions` varchar(2000) NULL,
            `Overrides_Language` int NULL,
            `Overrides_PrimaryColor` varchar(7) NULL,
            `Overrides_SecondaryColor` varchar(7) NULL,
            `Overrides_Tone` int NULL,
            CONSTRAINT `PK_Projects` PRIMARY KEY (`Id`),
            CONSTRAINT `AK_Projects_AccountId_Id` UNIQUE (`AccountId`, `Id`),
            CONSTRAINT `FK_Projects_Stores` FOREIGN KEY (`AccountId`, `StoreId`) REFERENCES `Stores` (`AccountId`, `Id`) ON DELETE RESTRICT,
            CONSTRAINT `FK_Projects_Creator` FOREIGN KEY (`CreatedBy`) REFERENCES `AspNetUsers` (`Id`) ON DELETE RESTRICT
        ) CHARACTER SET=utf8mb4;

        CREATE UNIQUE INDEX `UX_Projects_Creation` ON `Projects` (`AccountId`, `CreationKey`);

        CREATE INDEX `IX_Projects_Status` ON `Projects` (`AccountId`, `Status`, `UpdatedAtUtc`, `Id`);

        CREATE INDEX `IX_Projects_Store` ON `Projects` (`AccountId`, `StoreId`, `Id`);

        CREATE INDEX `IX_Projects_Creator` ON `Projects` (`CreatedBy`);

        CREATE TABLE `ProjectUploads` (
            `Id` bigint NOT NULL AUTO_INCREMENT,
            `AccountId` bigint NOT NULL,
            `ProjectId` bigint NOT NULL,
            `Operation` char(36) NOT NULL,
            `Name` varchar(500) NOT NULL,
            `StorageKey` varchar(40) NOT NULL,
            `Kind` int NOT NULL,
            `State` int NOT NULL,
            `ExpiresAtUtc` datetime(6) NOT NULL,
            `Bytes` bigint NOT NULL,
            `Digest` varchar(64) NULL,
            `Sheet` int NULL,
            `MappingVersion` char(36) NULL,
            `MappingJson` longtext NULL,
            CONSTRAINT `PK_ProjectUploads` PRIMARY KEY (`Id`),
            CONSTRAINT `AK_ProjectUploads_AccountId_ProjectId_Id` UNIQUE (`AccountId`, `ProjectId`, `Id`),
            CONSTRAINT `FK_ProjectUploads_Project` FOREIGN KEY (`AccountId`, `ProjectId`) REFERENCES `Projects` (`AccountId`, `Id`) ON DELETE RESTRICT
        ) CHARACTER SET=utf8mb4;

        CREATE UNIQUE INDEX `UX_ProjectUploads_Operation` ON `ProjectUploads` (`AccountId`, `ProjectId`, `Operation`);

        CREATE INDEX `IX_ProjectUploads_Digest` ON `ProjectUploads` (`AccountId`, `ProjectId`, `Digest`);

        CREATE INDEX `IX_ProjectUploads_Expiry` ON `ProjectUploads` (`State`, `ExpiresAtUtc`);

        CREATE TABLE `ProjectProducts` (
            `Id` bigint NOT NULL AUTO_INCREMENT,
            `AccountId` bigint NOT NULL,
            `ProjectId` bigint NOT NULL,
            `UploadId` bigint NULL,
            `MappingVersion` char(36) NULL,
            `SourceRow` bigint NULL,
            `OriginalJson` longtext NULL,
            `ValuesJson` longtext NOT NULL,
            `Name` varchar(240) NULL,
            `Sku` varchar(160) NULL,
            `Category` varchar(240) NULL,
            `Issues` varchar(800) NULL,
            `Removed` tinyint(1) NOT NULL,
            CONSTRAINT `PK_ProjectProducts` PRIMARY KEY (`Id`),
            CONSTRAINT `AK_ProjectProducts_AccountId_ProjectId_Id` UNIQUE (`AccountId`, `ProjectId`, `Id`),
            CONSTRAINT `FK_ProjectProducts_Project` FOREIGN KEY (`AccountId`, `ProjectId`) REFERENCES `Projects` (`AccountId`, `Id`) ON DELETE RESTRICT,
            CONSTRAINT `FK_ProjectProducts_Upload` FOREIGN KEY (`AccountId`, `ProjectId`, `UploadId`) REFERENCES `ProjectUploads` (`AccountId`, `ProjectId`, `Id`) ON DELETE RESTRICT
        ) CHARACTER SET=utf8mb4;

        CREATE UNIQUE INDEX `UX_ProjectProducts_Source` ON `ProjectProducts` (`AccountId`, `ProjectId`, `UploadId`, `MappingVersion`, `SourceRow`);

        CREATE INDEX `IX_ProjectProducts_Sku` ON `ProjectProducts` (`AccountId`, `ProjectId`, `Sku`, `Id`);

        CREATE INDEX `IX_ProjectProducts_List` ON `ProjectProducts` (`AccountId`, `ProjectId`, `Removed`, `Id`);

        CREATE TABLE `ProjectImages` (
            `Id` bigint NOT NULL AUTO_INCREMENT,
            `AccountId` bigint NOT NULL,
            `ProjectId` bigint NOT NULL,
            `UploadId` bigint NOT NULL,
            `ProductId` bigint NULL,
            `Name` varchar(500) NOT NULL,
            `StorageKey` varchar(40) NOT NULL,
            `MediaType` varchar(32) NOT NULL,
            `Digest` varchar(64) NOT NULL,
            `Order` int NOT NULL,
            `Match` int NOT NULL,
            `Removed` tinyint(1) NOT NULL,
            CONSTRAINT `PK_ProjectImages` PRIMARY KEY (`Id`),
            CONSTRAINT `FK_ProjectImages_Upload` FOREIGN KEY (`AccountId`, `ProjectId`, `UploadId`) REFERENCES `ProjectUploads` (`AccountId`, `ProjectId`, `Id`) ON DELETE RESTRICT,
            CONSTRAINT `FK_ProjectImages_Product` FOREIGN KEY (`AccountId`, `ProjectId`, `ProductId`) REFERENCES `ProjectProducts` (`AccountId`, `ProjectId`, `Id`) ON DELETE RESTRICT
        ) CHARACTER SET=utf8mb4;

        CREATE INDEX `IX_ProjectImages_Upload` ON `ProjectImages` (`AccountId`, `ProjectId`, `UploadId`);

        CREATE INDEX `IX_ProjectImages_Product` ON `ProjectImages` (`AccountId`, `ProjectId`, `ProductId`, `Order`, `Id`);

        CREATE INDEX `IX_ProjectImages_Match` ON `ProjectImages` (`AccountId`, `ProjectId`, `Removed`, `Match`, `Id`);

        CREATE INDEX `IX_ProjectImages_Digest` ON `ProjectImages` (`AccountId`, `ProjectId`, `Digest`);

        CREATE TABLE `ProjectMatchKeys` (
            `AccountId` bigint NOT NULL,
            `ProjectId` bigint NOT NULL,
            `ProductId` bigint NOT NULL,
            `Digest` varchar(64) NOT NULL,
            CONSTRAINT `PK_ProjectMatchKeys` PRIMARY KEY (`AccountId`, `ProjectId`, `ProductId`, `Digest`),
            CONSTRAINT `FK_ProjectMatchKeys_Product` FOREIGN KEY (`AccountId`, `ProjectId`, `ProductId`) REFERENCES `ProjectProducts` (`AccountId`, `ProjectId`, `Id`) ON DELETE RESTRICT
        ) CHARACTER SET=utf8mb4;

        CREATE INDEX `IX_ProjectMatchKeys_Digest` ON `ProjectMatchKeys` (`AccountId`, `ProjectId`, `Digest`, `ProductId`);

        INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
        VALUES ('20261216120000_ProjectCatalogIntake', '10.0.16');

        COMMIT;
    ELSEIF NOT ((SELECT GROUP_CONCAT(MigrationId ORDER BY MigrationId SEPARATOR '|') FROM __EFMigrationsHistory)
        <=> '20261208013436_InitialIdentity|20261208024221_RegistrationAndEmailVerification|20261208040630_ServerAccountSessions|20261208042838_PasswordRecovery|20261208071742_RolesPermissionsAndAudit|20261208171512_MerchantTeamMemberships|20261208174530_MerchantInvitationOutbox|20261208174858_MerchantTenantMembershipCutover|20261208185710_TwoFactorAuthentication|20261208195717_AccountSettingsAndDeletion|20261208205720_SecurityAuditHardening|20261212214517_StoreManagement|20261216120000_ProjectCatalogIntake') THEN
        IF NOT ((SELECT GROUP_CONCAT(MigrationId ORDER BY MigrationId SEPARATOR '|') FROM __EFMigrationsHistory)
            <=> '20261208013436_InitialIdentity|20261208024221_RegistrationAndEmailVerification|20261208040630_ServerAccountSessions|20261208042838_PasswordRecovery|20261208071742_RolesPermissionsAndAudit|20261208171512_MerchantTeamMemberships|20261208174530_MerchantInvitationOutbox|20261208174858_MerchantTenantMembershipCutover|20261208185710_TwoFactorAuthentication|20261208195717_AccountSettingsAndDeletion|20261208205720_SecurityAuditHardening|20261212214517_StoreManagement|20261216120000_ProjectCatalogIntake|20261218172547_WalletAndPricing')
            AND NOT ((SELECT GROUP_CONCAT(MigrationId ORDER BY MigrationId SEPARATOR '|') FROM __EFMigrationsHistory)
                <=> '20261208013436_InitialIdentity|20261208024221_RegistrationAndEmailVerification|20261208040630_ServerAccountSessions|20261208042838_PasswordRecovery|20261208071742_RolesPermissionsAndAudit|20261208171512_MerchantTeamMemberships|20261208174530_MerchantInvitationOutbox|20261208174858_MerchantTenantMembershipCutover|20261208185710_TwoFactorAuthentication|20261208195717_AccountSettingsAndDeletion|20261208205720_SecurityAuditHardening|20261212214517_StoreManagement|20261216120000_ProjectCatalogIntake|20261218172547_WalletAndPricing|20261218182237_AiProcessing') THEN
            SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Unexpected migration history. Inspect the schema before retrying.';
        END IF;
    END IF;

    IF (SELECT GROUP_CONCAT(MigrationId ORDER BY MigrationId SEPARATOR '|') FROM __EFMigrationsHistory)
        <=> '20261208013436_InitialIdentity|20261208024221_RegistrationAndEmailVerification|20261208040630_ServerAccountSessions|20261208042838_PasswordRecovery|20261208071742_RolesPermissionsAndAudit|20261208171512_MerchantTeamMemberships|20261208174530_MerchantInvitationOutbox|20261208174858_MerchantTenantMembershipCutover|20261208185710_TwoFactorAuthentication|20261208195717_AccountSettingsAndDeletion|20261208205720_SecurityAuditHardening|20261212214517_StoreManagement|20261216120000_ProjectCatalogIntake' THEN
        IF EXISTS (
            SELECT 1 FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME IN
                ('CreditWallets', 'CreditLedger', 'CreditQuotes', 'CreditReservations', 'CreditTrialUses',
                 'ServicePrices', 'CreditPackages', 'PaymentChannels', 'CreditPurchases')
        ) THEN
            SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Billing schema exists without its migration record. Inspect and restore before retrying.';
        END IF;

        CREATE TABLE `CreditPackages` (
            `Id` bigint NOT NULL AUTO_INCREMENT,
            `Version` char(36) NOT NULL,
            `Active` tinyint(1) NOT NULL,
            `Featured` tinyint(1) NOT NULL,
            `Position` int NOT NULL,
            `StartsUtc` datetime(6) NULL,
            `EndsUtc` datetime(6) NULL,
            `Credits` bigint NOT NULL,
            `Bonus` bigint NOT NULL,
            `Price` decimal(19,4) NOT NULL,
            `Currency` varchar(3) NOT NULL,
            `Settings` longtext NOT NULL,
            CONSTRAINT `PK_CreditPackages` PRIMARY KEY (`Id`),
            CONSTRAINT `CK_CreditPackages_Values` CHECK (Credits > 0 AND Bonus >= 0 AND Price > 0)
        ) CHARACTER SET=utf8mb4;

        CREATE TABLE `CreditQuotes` (
            `Reference` char(36) NOT NULL,
            `AccountId` bigint NOT NULL,
            `ProjectId` bigint NOT NULL,
            `MerchantId` bigint NOT NULL,
            `ProjectVersion` char(36) NOT NULL,
            `ExpiresUtc` datetime(6) NOT NULL,
            `AcceptedUtc` datetime(6) NULL,
            `Snapshot` longtext NOT NULL,
            `Required` bigint NOT NULL,
            CONSTRAINT `PK_CreditQuotes` PRIMARY KEY (`Reference`),
            CONSTRAINT `AK_CreditQuotes_AccountId_Reference` UNIQUE (`AccountId`, `Reference`),
            CONSTRAINT `CK_CreditQuotes_Required` CHECK (Required >= 0),
            CONSTRAINT `FK_CreditQuotes_AspNetUsers_MerchantId` FOREIGN KEY (`MerchantId`) REFERENCES `AspNetUsers` (`Id`) ON DELETE RESTRICT,
            CONSTRAINT `FK_CreditQuotes_Projects_AccountId_ProjectId` FOREIGN KEY (`AccountId`, `ProjectId`) REFERENCES `Projects` (`AccountId`, `Id`) ON DELETE RESTRICT
        ) CHARACTER SET=utf8mb4;

        CREATE TABLE `CreditWallets` (
            `AccountId` bigint NOT NULL,
            `Available` bigint NOT NULL,
            `Reserved` bigint NOT NULL,
            `Purchased` bigint NOT NULL,
            `Consumed` bigint NOT NULL,
            `Promotional` bigint NOT NULL,
            `Refunded` bigint NOT NULL,
            CONSTRAINT `PK_CreditWallets` PRIMARY KEY (`AccountId`),
            CONSTRAINT `CK_CreditWallets_Balances` CHECK (Available >= 0 AND Reserved >= 0 AND Purchased >= 0 AND Consumed >= 0 AND Promotional >= 0 AND Refunded >= 0),
            CONSTRAINT `FK_CreditWallets_Accounts_AccountId` FOREIGN KEY (`AccountId`) REFERENCES `Accounts` (`Id`) ON DELETE RESTRICT
        ) CHARACTER SET=utf8mb4;

        CREATE TABLE `PaymentChannels` (
            `Id` bigint NOT NULL AUTO_INCREMENT,
            `Version` char(36) NOT NULL,
            `Active` tinyint(1) NOT NULL,
            `Settings` longtext NOT NULL,
            CONSTRAINT `PK_PaymentChannels` PRIMARY KEY (`Id`)
        ) CHARACTER SET=utf8mb4;

        CREATE TABLE `ServicePrices` (
            `Service` int NOT NULL,
            `Version` int NOT NULL,
            `ArabicName` varchar(120) NOT NULL,
            `EnglishName` varchar(120) NOT NULL,
            `Unit` int NOT NULL,
            `Credits` bigint NULL,
            `ProviderCost` decimal(19,4) NULL,
            `Currency` varchar(3) NULL,
            `Active` tinyint(1) NOT NULL,
            `Trial` tinyint(1) NOT NULL,
            `EffectiveUtc` datetime(6) NOT NULL,
            CONSTRAINT `PK_ServicePrices` PRIMARY KEY (`Service`, `Version`),
            CONSTRAINT `CK_ServicePrices_Cost` CHECK ((Credits IS NULL OR Credits >= 0) AND (ProviderCost IS NULL OR ProviderCost >= 0) AND (Active = 0 OR Credits IS NOT NULL))
        ) CHARACTER SET=utf8mb4;

        CREATE TABLE `CreditReservations` (
            `Id` bigint NOT NULL AUTO_INCREMENT,
            `AccountId` bigint NOT NULL,
            `Quote` char(36) NOT NULL,
            `Operation` char(36) NOT NULL,
            `ExpiresUtc` datetime(6) NOT NULL,
            `State` int NOT NULL,
            `SettledCredits` bigint NOT NULL,
            `SettlementDigest` varchar(64) NULL,
            CONSTRAINT `PK_CreditReservations` PRIMARY KEY (`Id`),
            CONSTRAINT `FK_CreditReservations_CreditQuotes_AccountId_Quote` FOREIGN KEY (`AccountId`, `Quote`) REFERENCES `CreditQuotes` (`AccountId`, `Reference`) ON DELETE RESTRICT
        ) CHARACTER SET=utf8mb4;

        CREATE TABLE `CreditLedger` (
            `Id` bigint NOT NULL AUTO_INCREMENT,
            `Reference` char(36) NOT NULL,
            `AccountId` bigint NOT NULL,
            `Kind` int NOT NULL,
            `Amount` bigint NOT NULL,
            `Before` bigint NOT NULL,
            `After` bigint NOT NULL,
            `ReservedBefore` bigint NOT NULL,
            `ReservedAfter` bigint NOT NULL,
            `ProjectId` bigint NULL,
            `Operation` char(36) NULL,
            `ActorId` bigint NOT NULL,
            `AtUtc` datetime(6) NOT NULL,
            `Reason` varchar(400) NOT NULL,
            `RequestKey` varchar(80) NOT NULL,
            CONSTRAINT `PK_CreditLedger` PRIMARY KEY (`Id`),
            CONSTRAINT `CK_CreditLedger_Balances` CHECK (`Before` >= 0 AND `After` >= 0 AND ReservedBefore >= 0 AND ReservedAfter >= 0),
            CONSTRAINT `FK_CreditLedger_AspNetUsers_ActorId` FOREIGN KEY (`ActorId`) REFERENCES `AspNetUsers` (`Id`) ON DELETE RESTRICT,
            CONSTRAINT `FK_CreditLedger_CreditWallets_AccountId` FOREIGN KEY (`AccountId`) REFERENCES `CreditWallets` (`AccountId`) ON DELETE RESTRICT,
            CONSTRAINT `FK_CreditLedger_Projects_AccountId_ProjectId` FOREIGN KEY (`AccountId`, `ProjectId`) REFERENCES `Projects` (`AccountId`, `Id`) ON DELETE RESTRICT
        ) CHARACTER SET=utf8mb4;

        CREATE TABLE `CreditPurchases` (
            `Id` bigint NOT NULL AUTO_INCREMENT,
            `AccountId` bigint NOT NULL,
            `MerchantId` bigint NOT NULL,
            `PackageId` bigint NOT NULL,
            `ChannelId` bigint NOT NULL,
            `Reference` char(36) NOT NULL,
            `PackageSnapshot` longtext NOT NULL,
            `ChannelSnapshot` longtext NOT NULL,
            `AmountDue` decimal(19,4) NOT NULL,
            `Currency` varchar(3) NOT NULL,
            `CreditUnits` bigint NOT NULL,
            `PaymentReference` varchar(100) NOT NULL,
            `NormalizedReference` varchar(100) NOT NULL,
            `ApprovedReference` varchar(100) NULL,
            `Status` int NOT NULL,
            `ReceiptKey` varchar(40) NULL,
            `ReceiptType` varchar(32) NULL,
            `CreatedUtc` datetime(6) NOT NULL,
            `DecidedBy` bigint NULL,
            `DecidedUtc` datetime(6) NULL,
            `Reason` varchar(400) NULL,
            CONSTRAINT `PK_CreditPurchases` PRIMARY KEY (`Id`),
            CONSTRAINT `CK_CreditPurchases_Values` CHECK (CreditUnits > 0 AND AmountDue > 0),
            CONSTRAINT `FK_CreditPurchases_AspNetUsers_DecidedBy` FOREIGN KEY (`DecidedBy`) REFERENCES `AspNetUsers` (`Id`) ON DELETE RESTRICT,
            CONSTRAINT `FK_CreditPurchases_AspNetUsers_MerchantId` FOREIGN KEY (`MerchantId`) REFERENCES `AspNetUsers` (`Id`) ON DELETE RESTRICT,
            CONSTRAINT `FK_CreditPurchases_CreditPackages_PackageId` FOREIGN KEY (`PackageId`) REFERENCES `CreditPackages` (`Id`) ON DELETE RESTRICT,
            CONSTRAINT `FK_CreditPurchases_CreditWallets_AccountId` FOREIGN KEY (`AccountId`) REFERENCES `CreditWallets` (`AccountId`) ON DELETE RESTRICT,
            CONSTRAINT `FK_CreditPurchases_PaymentChannels_ChannelId` FOREIGN KEY (`ChannelId`) REFERENCES `PaymentChannels` (`Id`) ON DELETE RESTRICT
        ) CHARACTER SET=utf8mb4;

        CREATE TABLE `CreditTrialUses` (
            `MerchantId` bigint NOT NULL,
            `ProductId` bigint NOT NULL,
            `ImageKey` bigint NOT NULL,
            `ReservationId` bigint NOT NULL,
            `Used` tinyint(1) NOT NULL,
            CONSTRAINT `PK_CreditTrialUses` PRIMARY KEY (`MerchantId`, `ProductId`, `ImageKey`),
            CONSTRAINT `FK_CreditTrialUses_AspNetUsers_MerchantId` FOREIGN KEY (`MerchantId`) REFERENCES `AspNetUsers` (`Id`) ON DELETE RESTRICT,
            CONSTRAINT `FK_CreditTrialUses_CreditReservations_ReservationId` FOREIGN KEY (`ReservationId`) REFERENCES `CreditReservations` (`Id`) ON DELETE RESTRICT
        ) CHARACTER SET=utf8mb4;

        CREATE INDEX `IX_CreditLedger_AccountId_AtUtc_Id` ON `CreditLedger` (`AccountId`, `AtUtc`, `Id`);

        CREATE INDEX `IX_CreditLedger_AccountId_ProjectId_Kind` ON `CreditLedger` (`AccountId`, `ProjectId`, `Kind`);

        CREATE UNIQUE INDEX `IX_CreditLedger_AccountId_RequestKey` ON `CreditLedger` (`AccountId`, `RequestKey`);

        CREATE INDEX `IX_CreditLedger_ActorId` ON `CreditLedger` (`ActorId`);

        CREATE UNIQUE INDEX `IX_CreditLedger_Reference` ON `CreditLedger` (`Reference`);

        CREATE INDEX `IX_CreditPackages_Active_Position_Id` ON `CreditPackages` (`Active`, `Position`, `Id`);

        CREATE INDEX `IX_CreditPurchases_AccountId_CreatedUtc_Id` ON `CreditPurchases` (`AccountId`, `CreatedUtc`, `Id`);

        CREATE UNIQUE INDEX `IX_CreditPurchases_AccountId_Reference` ON `CreditPurchases` (`AccountId`, `Reference`);

        CREATE UNIQUE INDEX `IX_CreditPurchases_ChannelId_ApprovedReference` ON `CreditPurchases` (`ChannelId`, `ApprovedReference`);

        CREATE INDEX `IX_CreditPurchases_DecidedBy` ON `CreditPurchases` (`DecidedBy`);

        CREATE INDEX `IX_CreditPurchases_MerchantId` ON `CreditPurchases` (`MerchantId`);

        CREATE INDEX `IX_CreditPurchases_PackageId` ON `CreditPurchases` (`PackageId`);

        CREATE INDEX `IX_CreditPurchases_RequestReference` ON `CreditPurchases` (`AccountId`, `ChannelId`, `NormalizedReference`, `Status`);

        CREATE INDEX `IX_CreditPurchases_Status_CreatedUtc_Id` ON `CreditPurchases` (`Status`, `CreatedUtc`, `Id`);

        CREATE INDEX `IX_CreditQuotes_AccountId_ProjectId_ExpiresUtc` ON `CreditQuotes` (`AccountId`, `ProjectId`, `ExpiresUtc`);

        CREATE INDEX `IX_CreditQuotes_MerchantId` ON `CreditQuotes` (`MerchantId`);

        CREATE UNIQUE INDEX `IX_CreditReservations_AccountId_Operation` ON `CreditReservations` (`AccountId`, `Operation`);

        CREATE UNIQUE INDEX `IX_CreditReservations_AccountId_Quote` ON `CreditReservations` (`AccountId`, `Quote`);

        CREATE INDEX `IX_CreditReservations_State_ExpiresUtc` ON `CreditReservations` (`State`, `ExpiresUtc`);

        CREATE INDEX `IX_CreditTrialUses_ReservationId` ON `CreditTrialUses` (`ReservationId`);

        CREATE INDEX `IX_ServicePrices_Service_EffectiveUtc_Version` ON `ServicePrices` (`Service`, `EffectiveUtc`, `Version`);

        INSERT INTO CreditWallets (AccountId, Available, Reserved, Purchased, Consumed, Promotional, Refunded)
        SELECT Id, 0, 0, 0, 0, 0, 0 FROM Accounts;

        INSERT INTO ServicePrices (Service, Version, ArabicName, EnglishName, Unit, Active, Trial, EffectiveUtc) VALUES
            (1, 1, 'إزالة الخلفية', 'Background removal', 2, 0, 0, '2000-01-01'),
            (2, 1, 'تحسين الصورة', 'Image enhancement', 2, 0, 0, '2000-01-01'),
            (3, 1, 'تصحيح الإضاءة', 'Lighting correction', 2, 0, 0, '2000-01-01'),
            (4, 1, 'توليد خلفية', 'Background generation', 2, 0, 0, '2000-01-01'),
            (5, 1, 'تغيير مقاس الصورة', 'Image resizing', 2, 0, 0, '2000-01-01'),
            (6, 1, 'إظهار أبعاد المنتج', 'Product dimension overlays', 2, 0, 0, '2000-01-01'),
            (7, 1, 'نسخ إضافية للصور', 'Additional image variations', 3, 0, 0, '2000-01-01'),
            (8, 1, 'توليد عنوان المنتج', 'Product title generation', 1, 0, 0, '2000-01-01'),
            (9, 1, 'توليد وصف قصير', 'Short description generation', 1, 0, 0, '2000-01-01'),
            (10, 1, 'توليد وصف تفصيلي', 'Long description generation', 1, 0, 0, '2000-01-01'),
            (11, 1, 'توليد عنوان لمحركات البحث', 'SEO title generation', 1, 0, 0, '2000-01-01'),
            (12, 1, 'توليد وصف لمحركات البحث', 'SEO description generation', 1, 0, 0, '2000-01-01'),
            (13, 1, 'توليد الكلمات المفتاحية', 'Keyword generation', 1, 0, 0, '2000-01-01'),
            (14, 1, 'الترجمة', 'Translation', 1, 0, 0, '2000-01-01'),
            (15, 1, 'توليد محتوى ثنائي اللغة', 'Bilingual content generation', 1, 0, 0, '2000-01-01');

        INSERT INTO PlatformPermissions (Code)
        SELECT Code FROM (
            SELECT 'Platform.Pricing.Read' AS Code
            UNION ALL SELECT 'Platform.Pricing.Write'
            UNION ALL SELECT 'Platform.Payments.Channels.Write'
        ) AS billing
        WHERE NOT EXISTS (SELECT 1 FROM PlatformPermissions AS permission WHERE permission.Code = billing.Code);

        INSERT INTO PlatformRolePermissions (RoleId, Code)
        SELECT staffRole.Id, permission.Code
        FROM AspNetRoles AS staffRole CROSS JOIN PlatformPermissions AS permission
        WHERE ((staffRole.NormalizedName = 'SUPER ADMIN' AND permission.Code IN
            ('Platform.Pricing.Read', 'Platform.Pricing.Write', 'Platform.Payments.Channels.Write')) OR
            (staffRole.NormalizedName = 'FINANCE' AND permission.Code = 'Platform.Pricing.Read'))
            AND NOT EXISTS (SELECT 1 FROM PlatformRolePermissions AS grantRow
                WHERE grantRow.RoleId = staffRole.Id AND grantRow.Code = permission.Code);

        COMMIT;
        SET @rawnaq_wallet_install = 1;
    ELSEIF NOT ((SELECT GROUP_CONCAT(MigrationId ORDER BY MigrationId SEPARATOR '|') FROM __EFMigrationsHistory)
        <=> '20261208013436_InitialIdentity|20261208024221_RegistrationAndEmailVerification|20261208040630_ServerAccountSessions|20261208042838_PasswordRecovery|20261208071742_RolesPermissionsAndAudit|20261208171512_MerchantTeamMemberships|20261208174530_MerchantInvitationOutbox|20261208174858_MerchantTenantMembershipCutover|20261208185710_TwoFactorAuthentication|20261208195717_AccountSettingsAndDeletion|20261208205720_SecurityAuditHardening|20261212214517_StoreManagement|20261216120000_ProjectCatalogIntake|20261218172547_WalletAndPricing')
        AND NOT ((SELECT GROUP_CONCAT(MigrationId ORDER BY MigrationId SEPARATOR '|') FROM __EFMigrationsHistory)
            <=> '20261208013436_InitialIdentity|20261208024221_RegistrationAndEmailVerification|20261208040630_ServerAccountSessions|20261208042838_PasswordRecovery|20261208071742_RolesPermissionsAndAudit|20261208171512_MerchantTeamMemberships|20261208174530_MerchantInvitationOutbox|20261208174858_MerchantTenantMembershipCutover|20261208185710_TwoFactorAuthentication|20261208195717_AccountSettingsAndDeletion|20261208205720_SecurityAuditHardening|20261212214517_StoreManagement|20261216120000_ProjectCatalogIntake|20261218172547_WalletAndPricing|20261218182237_AiProcessing') THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Expected ProjectCatalogIntake or WalletAndPricing migration history.';
    END IF;

    SET @rawnaq_wallet_lock = initialization_lock;
END//
DELIMITER ;

-- MariaDB requires trigger creation outside an anonymous compound statement.
SET @rawnaq_wallet_statement = IF(@rawnaq_wallet_install = 1,
    'CREATE TRIGGER TR_CreditLedger_NoUpdate BEFORE UPDATE ON CreditLedger FOR EACH ROW SIGNAL SQLSTATE ''45000'' SET MESSAGE_TEXT = ''Credit ledger entries are immutable''',
    'DO 0');
PREPARE rawnaq_wallet_ddl FROM @rawnaq_wallet_statement;
EXECUTE rawnaq_wallet_ddl;
DEALLOCATE PREPARE rawnaq_wallet_ddl;

SET @rawnaq_wallet_statement = IF(@rawnaq_wallet_install = 1,
    'CREATE TRIGGER TR_CreditLedger_NoDelete BEFORE DELETE ON CreditLedger FOR EACH ROW SIGNAL SQLSTATE ''45000'' SET MESSAGE_TEXT = ''Credit ledger entries are immutable''',
    'DO 0');
PREPARE rawnaq_wallet_ddl FROM @rawnaq_wallet_statement;
EXECUTE rawnaq_wallet_ddl;
DEALLOCATE PREPARE rawnaq_wallet_ddl;

DELIMITER //
BEGIN NOT ATOMIC
    DECLARE EXIT HANDLER FOR SQLEXCEPTION
    BEGIN
        ROLLBACK;
        IF @rawnaq_wallet_lock IS NOT NULL THEN
            DO RELEASE_LOCK(@rawnaq_wallet_lock);
        END IF;
        SET @rawnaq_wallet_lock = NULL, @rawnaq_wallet_install = 0, @rawnaq_wallet_statement = NULL;
        RESIGNAL;
    END;

    IF @rawnaq_wallet_lock IS NULL OR NOT (IS_USED_LOCK(@rawnaq_wallet_lock) <=> CONNECTION_ID()) THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'The Rawnaq migration lock was lost.';
    END IF;
    IF (SELECT COUNT(*) FROM information_schema.TRIGGERS
        WHERE TRIGGER_SCHEMA = DATABASE() AND EVENT_OBJECT_TABLE = 'CreditLedger' AND ACTION_TIMING = 'BEFORE'
            AND ((TRIGGER_NAME = 'TR_CreditLedger_NoUpdate' AND EVENT_MANIPULATION = 'UPDATE') OR
                 (TRIGGER_NAME = 'TR_CreditLedger_NoDelete' AND EVENT_MANIPULATION = 'DELETE'))) <> 2 THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'The two credit ledger immutability triggers are required.';
    END IF;

    IF @rawnaq_wallet_install = 1 THEN
        INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
        VALUES ('20261218172547_WalletAndPricing', '10.0.16');
        COMMIT;
    END IF;

    IF (SELECT GROUP_CONCAT(MigrationId ORDER BY MigrationId SEPARATOR '|') FROM __EFMigrationsHistory)
        <=> '20261208013436_InitialIdentity|20261208024221_RegistrationAndEmailVerification|20261208040630_ServerAccountSessions|20261208042838_PasswordRecovery|20261208071742_RolesPermissionsAndAudit|20261208171512_MerchantTeamMemberships|20261208174530_MerchantInvitationOutbox|20261208174858_MerchantTenantMembershipCutover|20261208185710_TwoFactorAuthentication|20261208195717_AccountSettingsAndDeletion|20261208205720_SecurityAuditHardening|20261212214517_StoreManagement|20261216120000_ProjectCatalogIntake|20261218172547_WalletAndPricing' THEN
        IF EXISTS (
            SELECT 1 FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME IN
                ('AiQueueGate', 'AiProviders', 'AiPrompts', 'AiWorkers', 'AiJobs', 'AiOperations', 'AiAttempts', 'AiAssetNotices')
        ) THEN
            SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'AI schema exists without its migration record. Inspect and restore before retrying.';
        END IF;

        CREATE TABLE `AiJobs` (
            `Id` char(36) NOT NULL,
            `AccountId` bigint NULL,
            `ProjectId` bigint NULL,
            `ActorId` bigint NOT NULL,
            `Quote` char(36) NULL,
            `ChargePlan` longtext NOT NULL,
            `State` int NOT NULL,
            `CreatedUtc` datetime(6) NOT NULL,
            `EndedUtc` datetime(6) NULL,
            `Credits` bigint NOT NULL,
            `SampleImageKey` varchar(40) NULL,
            CONSTRAINT `PK_AiJobs` PRIMARY KEY (`Id`),
            CONSTRAINT `FK_AiJobs_AspNetUsers_ActorId` FOREIGN KEY (`ActorId`) REFERENCES `AspNetUsers` (`Id`) ON DELETE RESTRICT,
            CONSTRAINT `FK_AiJobs_Projects_AccountId_ProjectId` FOREIGN KEY (`AccountId`, `ProjectId`) REFERENCES `Projects` (`AccountId`, `Id`) ON DELETE RESTRICT
        ) CHARACTER SET=utf8mb4;

        CREATE TABLE `AiPrompts` (
            `Id` bigint NOT NULL AUTO_INCREMENT,
            `Service` int NOT NULL,
            `Version` int NOT NULL,
            `Template` varchar(3000) NOT NULL,
            `Active` tinyint(1) NOT NULL,
            `ActorId` bigint NOT NULL,
            `CreatedUtc` datetime(6) NOT NULL,
            CONSTRAINT `PK_AiPrompts` PRIMARY KEY (`Id`)
        ) CHARACTER SET=utf8mb4;

        CREATE TABLE `AiProviders` (
            `Id` bigint NOT NULL AUTO_INCREMENT,
            `Version` char(36) NOT NULL,
            `Settings` longtext NOT NULL,
            CONSTRAINT `PK_AiProviders` PRIMARY KEY (`Id`)
        ) CHARACTER SET=utf8mb4;

        CREATE TABLE `AiQueueGate` (
            `Id` int NOT NULL,
            CONSTRAINT `PK_AiQueueGate` PRIMARY KEY (`Id`)
        ) CHARACTER SET=utf8mb4;

        CREATE TABLE `AiWorkers` (
            `Id` char(36) NOT NULL,
            `Version` char(36) NOT NULL,
            `Active` tinyint(1) NOT NULL,
            `Images` tinyint(1) NOT NULL,
            `Text` tinyint(1) NOT NULL,
            `Name` varchar(120) NOT NULL,
            `SecretHash` varchar(64) NOT NULL,
            `Models` longtext NOT NULL,
            `ImageReady` tinyint(1) NOT NULL,
            `SeenUtc` datetime(6) NULL,
            CONSTRAINT `PK_AiWorkers` PRIMARY KEY (`Id`)
        ) CHARACTER SET=utf8mb4;

        CREATE TABLE `AiOperations` (
            `Id` char(36) NOT NULL,
            `JobId` char(36) NOT NULL,
            `AccountId` bigint NULL,
            `ProjectId` bigint NULL,
            `ProductId` bigint NULL,
            `ImageId` bigint NULL,
            `ProviderId` bigint NOT NULL,
            `Kind` int NOT NULL,
            `Model` varchar(100) NOT NULL,
            `Service` int NOT NULL,
            `PromptId` bigint NULL,
            `Snapshot` longtext NOT NULL,
            `Facts` longtext NULL,
            `Language` varchar(2) NULL,
            `ResultJson` longtext NULL,
            `ResultKey` varchar(40) NULL,
            `ResultType` varchar(32) NULL,
            `State` int NOT NULL,
            `AvailableUtc` datetime(6) NOT NULL,
            `LeaseUntilUtc` datetime(6) NULL,
            `LeaseId` char(36) NULL,
            `WorkerId` char(36) NULL,
            `Attempts` int NOT NULL,
            `Error` int NOT NULL,
            `ImageWarning` varchar(100) NULL,
            CONSTRAINT `PK_AiOperations` PRIMARY KEY (`Id`),
            CONSTRAINT `FK_AiOperations_AiJobs_JobId` FOREIGN KEY (`JobId`) REFERENCES `AiJobs` (`Id`) ON DELETE RESTRICT,
            CONSTRAINT `FK_AiOperations_AiPrompts_PromptId` FOREIGN KEY (`PromptId`) REFERENCES `AiPrompts` (`Id`) ON DELETE RESTRICT,
            CONSTRAINT `FK_AiOperations_AiProviders_ProviderId` FOREIGN KEY (`ProviderId`) REFERENCES `AiProviders` (`Id`) ON DELETE RESTRICT
        ) CHARACTER SET=utf8mb4;

        CREATE TABLE `AiAttempts` (
            `Id` char(36) NOT NULL,
            `OperationId` char(36) NOT NULL,
            `WorkerId` char(36) NULL,
            `ClaimRequest` char(36) NULL,
            `ProviderId` bigint NOT NULL,
            `ActorId` bigint NOT NULL,
            `StartedUtc` datetime(6) NOT NULL,
            `EndedUtc` datetime(6) NULL,
            `InputTokens` int NULL,
            `OutputTokens` int NULL,
            `DurationMs` int NULL,
            `Images` int NOT NULL,
            `Error` int NOT NULL,
            `ProviderCost` decimal(19,6) NULL,
            `Currency` varchar(3) NULL,
            `CostKind` int NOT NULL,
            `MerchantCredits` bigint NOT NULL,
            CONSTRAINT `PK_AiAttempts` PRIMARY KEY (`Id`),
            CONSTRAINT `FK_AiAttempts_AiOperations_OperationId` FOREIGN KEY (`OperationId`) REFERENCES `AiOperations` (`Id`) ON DELETE RESTRICT
        ) CHARACTER SET=utf8mb4;

        CREATE INDEX `IX_AiAttempts_ActorId_StartedUtc` ON `AiAttempts` (`ActorId`, `StartedUtc`);

        CREATE INDEX `IX_AiAttempts_OperationId` ON `AiAttempts` (`OperationId`);

        CREATE INDEX `IX_AiAttempts_ProviderId_StartedUtc` ON `AiAttempts` (`ProviderId`, `StartedUtc`);

        CREATE UNIQUE INDEX `IX_AiAttempts_WorkerId_ClaimRequest` ON `AiAttempts` (`WorkerId`, `ClaimRequest`);

        CREATE INDEX `IX_AiJobs_AccountId_ProjectId_CreatedUtc` ON `AiJobs` (`AccountId`, `ProjectId`, `CreatedUtc`);

        CREATE UNIQUE INDEX `IX_AiJobs_AccountId_Quote` ON `AiJobs` (`AccountId`, `Quote`);

        CREATE INDEX `IX_AiJobs_ActorId_CreatedUtc` ON `AiJobs` (`ActorId`, `CreatedUtc`);

        CREATE INDEX `IX_AiOperations_JobId_State` ON `AiOperations` (`JobId`, `State`);

        CREATE INDEX `IX_AiOperations_PromptId` ON `AiOperations` (`PromptId`);

        CREATE INDEX `IX_AiOperations_ProviderId` ON `AiOperations` (`ProviderId`);

        CREATE INDEX `IX_AiOperations_State_AvailableUtc_Id` ON `AiOperations` (`State`, `AvailableUtc`, `Id`);

        CREATE INDEX `IX_AiOperations_State_LeaseUntilUtc` ON `AiOperations` (`State`, `LeaseUntilUtc`);

        CREATE INDEX `IX_AiOperations_WorkerId_State` ON `AiOperations` (`WorkerId`, `State`);

        CREATE INDEX `IX_AiPrompts_Service_Active` ON `AiPrompts` (`Service`, `Active`);

        CREATE UNIQUE INDEX `IX_AiPrompts_Service_Version` ON `AiPrompts` (`Service`, `Version`);

        CREATE TABLE `AiAssetNotices` (
            `JobId` char(36) NOT NULL,
            `Days` int NOT NULL,
            `RecipientId` bigint NOT NULL,
            `SentUtc` datetime(6) NULL,
            CONSTRAINT `PK_AiAssetNotices` PRIMARY KEY (`JobId`, `Days`),
            CONSTRAINT `FK_AiAssetNotices_AiJobs_JobId` FOREIGN KEY (`JobId`) REFERENCES `AiJobs` (`Id`) ON DELETE RESTRICT
        ) CHARACTER SET=utf8mb4;

        INSERT INTO AiQueueGate (Id) VALUES (1);

        INSERT INTO ServicePrices (Service, Version, ArabicName, EnglishName, Unit, Active, Trial, EffectiveUtc)
        VALUES (16, 1, 'استخراج خصائص المنتج', 'Product attribute extraction', 1, 0, 0, '2000-01-01');

        INSERT INTO AiPrompts (Service, Version, Template, Active, ActorId, CreatedUtc) VALUES
        (8, 1, 'Select a concise title from {{ProductName}} and {{Brand}}.', 1, 0, UTC_TIMESTAMP()),
        (9, 1, 'Select concise facts from {{OriginalDescription}} for {{TargetAudience}}.', 1, 0, UTC_TIMESTAMP()),
        (10, 1, 'Organize verified details from {{OriginalDescription}} and {{Attributes}}.', 1, 0, UTC_TIMESTAMP()),
        (11, 1, 'Select a factual SEO title from {{ProductName}} and {{Category}}.', 1, 0, UTC_TIMESTAMP()),
        (12, 1, 'Select a factual SEO description from {{OriginalDescription}}.', 1, 0, UTC_TIMESTAMP()),
        (13, 1, 'Select exact search terms from {{Category}} and {{ProductName}}.', 1, 0, UTC_TIMESTAMP()),
        (14, 1, 'Translate {{OriginalDescription}} literally into {{Language}}.', 1, 0, UTC_TIMESTAMP()),
        (15, 1, 'Produce a faithful product draft for {{Language}}.', 1, 0, UTC_TIMESTAMP()),
        (16, 1, 'Extract explicit facts from {{Attributes}} and {{OriginalDescription}}.', 1, 0, UTC_TIMESTAMP());

        INSERT INTO PlatformPermissions (Code)
        SELECT ai.Code FROM (SELECT 'Platform.AI.Read' AS Code UNION ALL SELECT 'Platform.AI.Manage') ai
        WHERE NOT EXISTS (SELECT 1 FROM PlatformPermissions existing WHERE existing.Code = ai.Code);

        INSERT INTO PlatformRolePermissions (RoleId, Code)
        SELECT staffRole.Id, permission.Code FROM AspNetRoles staffRole CROSS JOIN PlatformPermissions permission
        WHERE ((staffRole.NormalizedName = 'SUPER ADMIN' AND permission.Code IN ('Platform.AI.Read', 'Platform.AI.Manage')) OR
            (staffRole.NormalizedName = 'OPERATIONS' AND permission.Code = 'Platform.AI.Read'))
            AND NOT EXISTS (SELECT 1 FROM PlatformRolePermissions grantRow
                WHERE grantRow.RoleId = staffRole.Id AND grantRow.Code = permission.Code);

        INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
        VALUES ('20261218182237_AiProcessing', '10.0.16');

        COMMIT;
    ELSEIF NOT ((SELECT GROUP_CONCAT(MigrationId ORDER BY MigrationId SEPARATOR '|') FROM __EFMigrationsHistory)
        <=> '20261208013436_InitialIdentity|20261208024221_RegistrationAndEmailVerification|20261208040630_ServerAccountSessions|20261208042838_PasswordRecovery|20261208071742_RolesPermissionsAndAudit|20261208171512_MerchantTeamMemberships|20261208174530_MerchantInvitationOutbox|20261208174858_MerchantTenantMembershipCutover|20261208185710_TwoFactorAuthentication|20261208195717_AccountSettingsAndDeletion|20261208205720_SecurityAuditHardening|20261212214517_StoreManagement|20261216120000_ProjectCatalogIntake|20261218172547_WalletAndPricing|20261218182237_AiProcessing') THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Expected WalletAndPricing or AiProcessing migration history.';
    END IF;

    DO RELEASE_LOCK(@rawnaq_wallet_lock);
    SET @rawnaq_wallet_lock = NULL, @rawnaq_wallet_install = 0, @rawnaq_wallet_statement = NULL;
END//
DELIMITER ;
