START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261206110741_AddMovieSeoContent') THEN
    ALTER TABLE "Movies" ADD "DescriptionVi" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261206110741_AddMovieSeoContent') THEN
    ALTER TABLE "Movies" ADD "SeoIntro" text;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261206110741_AddMovieSeoContent') THEN
    ALTER TABLE "Movies" ADD "SeoIntroStatus" character varying(16);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261206110741_AddMovieSeoContent') THEN
    ALTER TABLE "Movies" ADD "SeoIntroUpdatedAt" timestamp without time zone;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261206110741_AddMovieSeoContent') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261206110741_AddMovieSeoContent', '9.0.9');
    END IF;
END $EF$;
COMMIT;

