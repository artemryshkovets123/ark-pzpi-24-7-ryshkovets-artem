CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
    "MigrationId" character varying(150) NOT NULL,
    "ProductVersion" character varying(32) NOT NULL,
    CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY ("MigrationId")
);

START TRANSACTION;
CREATE EXTENSION IF NOT EXISTS btree_gist;

CREATE TABLE "Exercises" (
    "Id" uuid NOT NULL,
    "Name" character varying(120) NOT NULL,
    "IsAllowed" boolean NOT NULL,
    CONSTRAINT "PK_Exercises" PRIMARY KEY ("Id")
);

CREATE TABLE "Roles" (
    "Name" character varying(32) NOT NULL,
    CONSTRAINT "PK_Roles" PRIMARY KEY ("Name")
);

CREATE TABLE "Stands" (
    "Id" uuid NOT NULL,
    "Name" character varying(120) NOT NULL,
    "IsActive" boolean NOT NULL,
    CONSTRAINT "PK_Stands" PRIMARY KEY ("Id")
);

CREATE TABLE "ExerciseVersions" (
    "Id" uuid NOT NULL,
    "ExerciseId" uuid NOT NULL,
    "Version" character varying(32) NOT NULL,
    "ParameterSchemaJson" jsonb NOT NULL,
    CONSTRAINT "PK_ExerciseVersions" PRIMARY KEY ("Id"),
    CONSTRAINT "FK_ExerciseVersions_Exercises_ExerciseId" FOREIGN KEY ("ExerciseId") REFERENCES "Exercises" ("Id") ON DELETE RESTRICT
);

CREATE TABLE "Users" (
    "Id" uuid NOT NULL,
    "Email" character varying(320) NOT NULL,
    "PasswordHash" character varying(512) NOT NULL,
    "RoleName" character varying(32) NOT NULL,
    "CreatedAtUtc" timestamp with time zone NOT NULL,
    CONSTRAINT "PK_Users" PRIMARY KEY ("Id"),
    CONSTRAINT "FK_Users_Roles_RoleName" FOREIGN KEY ("RoleName") REFERENCES "Roles" ("Name") ON DELETE RESTRICT
);

CREATE TABLE "IoTDevices" (
    "Id" uuid NOT NULL,
    "StandId" uuid NOT NULL,
    "Name" character varying(120) NOT NULL,
    "KeyHash" character varying(64) NOT NULL,
    "IsActive" boolean NOT NULL,
    "CreatedAtUtc" timestamp with time zone NOT NULL,
    CONSTRAINT "PK_IoTDevices" PRIMARY KEY ("Id"),
    CONSTRAINT "FK_IoTDevices_Stands_StandId" FOREIGN KEY ("StandId") REFERENCES "Stands" ("Id") ON DELETE RESTRICT
);

CREATE TABLE "AuditEvents" (
    "Id" uuid NOT NULL,
    "UserId" uuid,
    "Action" character varying(80) NOT NULL,
    "EntityType" character varying(80) NOT NULL,
    "EntityId" uuid,
    "AtUtc" timestamp with time zone NOT NULL,
    "DetailsJson" jsonb,
    CONSTRAINT "PK_AuditEvents" PRIMARY KEY ("Id"),
    CONSTRAINT "FK_AuditEvents_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE RESTRICT
);

CREATE TABLE "QuotaSettings" (
    "UserId" uuid NOT NULL,
    "DailyMinutes" integer NOT NULL,
    CONSTRAINT "PK_QuotaSettings" PRIMARY KEY ("UserId"),
    CONSTRAINT "CK_QuotaSettings_Minutes" CHECK ("DailyMinutes" > 0),
    CONSTRAINT "FK_QuotaSettings_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE CASCADE
);

CREATE TABLE "Reservations" (
    "Id" uuid NOT NULL,
    "UserId" uuid NOT NULL,
    "StandId" uuid NOT NULL,
    "StartUtc" timestamp with time zone NOT NULL,
    "EndUtc" timestamp with time zone NOT NULL,
    "Status" character varying(16) NOT NULL,
    "CreatedAtUtc" timestamp with time zone NOT NULL,
    CONSTRAINT "PK_Reservations" PRIMARY KEY ("Id"),
    CONSTRAINT "CK_Reservations_Duration" CHECK ("EndUtc" >= "StartUtc" + interval '1 minute' AND "EndUtc" <= "StartUtc" + interval '60 minutes'),
    CONSTRAINT "CK_Reservations_Status" CHECK ("Status" IN ('Active', 'Cancelled')),
    CONSTRAINT "FK_Reservations_Stands_StandId" FOREIGN KEY ("StandId") REFERENCES "Stands" ("Id") ON DELETE RESTRICT,
    CONSTRAINT "FK_Reservations_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "Users" ("Id") ON DELETE RESTRICT
);

CREATE TABLE "ExerciseRuns" (
    "Id" uuid NOT NULL,
    "ReservationId" uuid NOT NULL,
    "ExerciseVersionId" uuid NOT NULL,
    "Status" character varying(32) NOT NULL,
    "ParametersJson" jsonb NOT NULL,
    "ResultJson" jsonb,
    "CreatedAtUtc" timestamp with time zone NOT NULL,
    "EndedAtUtc" timestamp with time zone,
    CONSTRAINT "PK_ExerciseRuns" PRIMARY KEY ("Id"),
    CONSTRAINT "FK_ExerciseRuns_ExerciseVersions_ExerciseVersionId" FOREIGN KEY ("ExerciseVersionId") REFERENCES "ExerciseVersions" ("Id") ON DELETE RESTRICT,
    CONSTRAINT "FK_ExerciseRuns_Reservations_ReservationId" FOREIGN KEY ("ReservationId") REFERENCES "Reservations" ("Id") ON DELETE RESTRICT
);

CREATE TABLE "LocalConfirmations" (
    "Id" uuid NOT NULL,
    "ExerciseRunId" uuid NOT NULL,
    "OperatorUserId" uuid NOT NULL,
    "ConfirmedAtUtc" timestamp with time zone NOT NULL,
    "ExpiresAtUtc" timestamp with time zone NOT NULL,
    "UsedAtUtc" timestamp with time zone,
    CONSTRAINT "PK_LocalConfirmations" PRIMARY KEY ("Id"),
    CONSTRAINT "CK_LocalConfirmations_Expiry" CHECK ("ExpiresAtUtc" > "ConfirmedAtUtc"),
    CONSTRAINT "FK_LocalConfirmations_ExerciseRuns_ExerciseRunId" FOREIGN KEY ("ExerciseRunId") REFERENCES "ExerciseRuns" ("Id") ON DELETE RESTRICT,
    CONSTRAINT "FK_LocalConfirmations_Users_OperatorUserId" FOREIGN KEY ("OperatorUserId") REFERENCES "Users" ("Id") ON DELETE RESTRICT
);

CREATE TABLE "TelemetryEvents" (
    "Id" uuid NOT NULL,
    "ExerciseRunId" uuid NOT NULL,
    "StandId" uuid NOT NULL,
    "IoTDeviceId" uuid,
    "SequenceNumber" bigint NOT NULL,
    "CapturedAtUtc" timestamp with time zone NOT NULL,
    "Metric" character varying(80) NOT NULL,
    "Value" numeric(18,4) NOT NULL,
    "Unit" character varying(24) NOT NULL,
    CONSTRAINT "PK_TelemetryEvents" PRIMARY KEY ("Id"),
    CONSTRAINT "FK_TelemetryEvents_ExerciseRuns_ExerciseRunId" FOREIGN KEY ("ExerciseRunId") REFERENCES "ExerciseRuns" ("Id") ON DELETE RESTRICT,
    CONSTRAINT "FK_TelemetryEvents_IoTDevices_IoTDeviceId" FOREIGN KEY ("IoTDeviceId") REFERENCES "IoTDevices" ("Id") ON DELETE RESTRICT,
    CONSTRAINT "FK_TelemetryEvents_Stands_StandId" FOREIGN KEY ("StandId") REFERENCES "Stands" ("Id") ON DELETE RESTRICT
);

CREATE INDEX "IX_AuditEvents_AtUtc" ON "AuditEvents" ("AtUtc");

CREATE INDEX "IX_AuditEvents_UserId" ON "AuditEvents" ("UserId");

CREATE INDEX "IX_ExerciseRuns_ExerciseVersionId" ON "ExerciseRuns" ("ExerciseVersionId");

CREATE INDEX "IX_ExerciseRuns_ReservationId" ON "ExerciseRuns" ("ReservationId");

CREATE UNIQUE INDEX "IX_ExerciseVersions_ExerciseId_Version" ON "ExerciseVersions" ("ExerciseId", "Version");

CREATE INDEX "IX_IoTDevices_StandId" ON "IoTDevices" ("StandId");

CREATE INDEX "IX_LocalConfirmations_ExerciseRunId" ON "LocalConfirmations" ("ExerciseRunId");

CREATE INDEX "IX_LocalConfirmations_OperatorUserId" ON "LocalConfirmations" ("OperatorUserId");

CREATE INDEX "IX_Reservations_StandId_StartUtc" ON "Reservations" ("StandId", "StartUtc");

CREATE INDEX "IX_Reservations_UserId_StartUtc" ON "Reservations" ("UserId", "StartUtc");

CREATE UNIQUE INDEX "IX_TelemetryEvents_ExerciseRunId_SequenceNumber" ON "TelemetryEvents" ("ExerciseRunId", "SequenceNumber");

CREATE INDEX "IX_TelemetryEvents_IoTDeviceId" ON "TelemetryEvents" ("IoTDeviceId");

CREATE INDEX "IX_TelemetryEvents_StandId_CapturedAtUtc" ON "TelemetryEvents" ("StandId", "CapturedAtUtc");

CREATE UNIQUE INDEX "IX_Users_Email" ON "Users" ("Email");

CREATE INDEX "IX_Users_RoleName" ON "Users" ("RoleName");

ALTER TABLE "Reservations"
ADD CONSTRAINT "EX_Reservations_Stand_Time"
EXCLUDE USING gist (
    "StandId" WITH =,
    tstzrange("StartUtc", "EndUtc", '[)') WITH &&
) WHERE ("Status" = 'Active');

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261215232000_InitialCreate', '10.0.16');

COMMIT;

