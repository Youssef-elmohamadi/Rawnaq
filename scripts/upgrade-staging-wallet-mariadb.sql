-- Rawnaq Staging incremental wallet upgrade for db86330 on MariaDB 10.11.
-- Apply in one connection with the site stopped after backing up the existing schema and private files.
-- Applies 20261218172547_WalletAndPricing after the exact ProjectCatalogIntake baseline.
-- If DDL stops partway, inspect and restore the verified backup before retrying.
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

    IF NOT EXISTS (SELECT 1 FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = '__EFMigrationsHistory') THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Initialize the earlier migrations first.';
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
        <=> '20261208013436_InitialIdentity|20261208024221_RegistrationAndEmailVerification|20261208040630_ServerAccountSessions|20261208042838_PasswordRecovery|20261208071742_RolesPermissionsAndAudit|20261208171512_MerchantTeamMemberships|20261208174530_MerchantInvitationOutbox|20261208174858_MerchantTenantMembershipCutover|20261208185710_TwoFactorAuthentication|20261208195717_AccountSettingsAndDeletion|20261208205720_SecurityAuditHardening|20261212214517_StoreManagement|20261216120000_ProjectCatalogIntake|20261218172547_WalletAndPricing') THEN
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
    DO RELEASE_LOCK(@rawnaq_wallet_lock);
    SET @rawnaq_wallet_lock = NULL, @rawnaq_wallet_install = 0, @rawnaq_wallet_statement = NULL;
END//
DELIMITER ;
