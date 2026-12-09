-- Rawnaq Staging bootstrap for db86330 on MariaDB 10.11.
-- Run the whole file in one connection with the site stopped.
-- Generated from the eleven EF Core migrations through SecurityAuditHardening.
-- An incomplete application requires inspection and restoration before retry.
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
    ELSEIF EXISTS (SELECT 1 FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = '__EFMigrationsHistory') THEN
        IF NOT ((SELECT GROUP_CONCAT(MigrationId ORDER BY MigrationId SEPARATOR '|') FROM __EFMigrationsHistory)
                  <=> '20261208013436_InitialIdentity|20261208024221_RegistrationAndEmailVerification|20261208040630_ServerAccountSessions|20261208042838_PasswordRecovery|20261208071742_RolesPermissionsAndAudit|20261208171512_MerchantTeamMemberships|20261208174530_MerchantInvitationOutbox|20261208174858_MerchantTenantMembershipCutover|20261208185710_TwoFactorAuthentication|20261208195717_AccountSettingsAndDeletion|20261208205720_SecurityAuditHardening') THEN
            SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Unexpected migration history. Do not retry on a partially initialized database.';
        END IF;
    ELSE
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Initial setup requires an empty database.';
    END IF;

    DO RELEASE_LOCK(initialization_lock);
END//
DELIMITER ;
