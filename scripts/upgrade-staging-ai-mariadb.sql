-- Rawnaq Staging incremental AI processing upgrade for db86330 on MariaDB 10.11.
-- Run in one connection with the site stopped after backing up the database and private storage.
-- If DDL stops partway, inspect and restore the verified backup before retrying.
SET NAMES utf8mb4;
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
    IF NOT EXISTS (SELECT 1 FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = '__EFMigrationsHistory') THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Initialize the earlier migrations first.';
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

    DO RELEASE_LOCK(initialization_lock);
END//
DELIMITER ;
