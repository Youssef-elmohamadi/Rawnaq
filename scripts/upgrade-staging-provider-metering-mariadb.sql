-- Rawnaq Staging incremental provider metering upgrade for db86330 on MariaDB 10.11.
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
    SET @prior = '20261208013436_InitialIdentity|20261208024221_RegistrationAndEmailVerification|20261208040630_ServerAccountSessions|20261208042838_PasswordRecovery|20261208071742_RolesPermissionsAndAudit|20261208171512_MerchantTeamMemberships|20261208174530_MerchantInvitationOutbox|20261208174858_MerchantTenantMembershipCutover|20261208185710_TwoFactorAuthentication|20261208195717_AccountSettingsAndDeletion|20261208205720_SecurityAuditHardening|20261212214517_StoreManagement|20261216120000_ProjectCatalogIntake|20261218172547_WalletAndPricing|20261218182237_AiProcessing';
    SET @next = '20261222133345_ProviderAttemptMetering';
    SET @history = (SELECT GROUP_CONCAT(MigrationId ORDER BY MigrationId SEPARATOR '|') FROM __EFMigrationsHistory);
    IF @@group_concat_max_len < 1024 OR NOT ((BINARY @history <=> BINARY @prior) OR
            (BINARY @history <=> BINARY CONCAT(@prior,'|',@next))) OR NOT EXISTS
        (SELECT 1 FROM information_schema.TABLES WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='AiAttempts' AND ENGINE='InnoDB') THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Require exact migration 15 or 16 history and InnoDB AiAttempts.';
    END IF;
    SET @before_rows = (SELECT COUNT(*) FROM AiAttempts);
    IF BINARY @history = BINARY @prior THEN
        IF EXISTS (SELECT 1 FROM information_schema.COLUMNS WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='AiAttempts'
            AND COLUMN_NAME IN ('Model','EstimatedCost','ReservedTokens')) THEN
            SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Unexpected partial metering upgrade. Inspect before retry.';
        END IF;
        ALTER TABLE AiAttempts ADD COLUMN EstimatedCost decimal(19,6) NULL,
            ADD COLUMN Model varchar(100) NULL, ADD COLUMN ReservedTokens int NULL;
    END IF;
    IF (SELECT COUNT(*) FROM information_schema.COLUMNS WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='AiAttempts'
        AND IS_NULLABLE='YES' AND ((COLUMN_NAME='Model' AND DATA_TYPE='varchar' AND CHARACTER_MAXIMUM_LENGTH=100)
          OR (COLUMN_NAME='EstimatedCost' AND NUMERIC_PRECISION=19 AND NUMERIC_SCALE=6 AND DATA_TYPE='decimal')
          OR (COLUMN_NAME='ReservedTokens' AND DATA_TYPE='int'))) <> 3 OR @before_rows <> (SELECT COUNT(*) FROM AiAttempts) THEN
        SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Metering verification failed. Keep site offline.';
    END IF;
    IF BINARY @history = BINARY @prior THEN
        INSERT INTO __EFMigrationsHistory(MigrationId,ProductVersion) VALUES (@next,'10.0.16');
    END IF;
    DO RELEASE_LOCK(initialization_lock);
    SELECT 'RAWNAQ_VERIFIED' AS result, @next AS migration, @before_rows AS attempts;
END//
DELIMITER ;
