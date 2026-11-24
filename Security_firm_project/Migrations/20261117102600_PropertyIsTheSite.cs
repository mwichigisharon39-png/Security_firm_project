using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <inheritdoc />
    public partial class PropertyIsTheSite : Migration
    {
        /// <summary>Runs the SQL as its own dynamic batch, so the generated idempotent script compiles it after the earlier ALTER TABLE statements have run (a single batch would reject the new columns).</summary>
        private static string Dyn(string sql) => "EXEC(N'" + sql.Replace("'", "''") + "');";

        /// <summary>
        /// A property IS the site. Converts every row of [Site] into a [Properties] row (merging into the parent property when a site was linked to one),
        /// repoints all child rows (SiteId -> PropertyId), copies the site change request / handover item / inspection item tables across and drops [Site].
        /// Runs in the single migration transaction, so it is all-or-nothing.
        /// </summary>
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Attendance_Site_SiteId",
                table: "Attendance");

            migrationBuilder.DropForeignKey(
                name: "FK_ClientComplaints_Site_SiteId",
                table: "ClientComplaints");

            migrationBuilder.DropForeignKey(
                name: "FK_DigitalOB_Site_SiteId",
                table: "DigitalOB");

            migrationBuilder.DropForeignKey(
                name: "FK_EmergencyExitRequests_Site_SiteId",
                table: "EmergencyExitRequests");

            migrationBuilder.DropForeignKey(
                name: "FK_GuardRequirementRequests_Site_SiteId",
                table: "GuardRequirementRequests");

            migrationBuilder.DropForeignKey(
                name: "FK_PatrolCheckpoints_Site_SiteId",
                table: "PatrolCheckpoints");

            migrationBuilder.DropForeignKey(
                name: "FK_PatrolRounds_Site_SiteId",
                table: "PatrolRounds");

            migrationBuilder.DropForeignKey(
                name: "FK_PatrolRoutes_Site_SiteId",
                table: "PatrolRoutes");

            migrationBuilder.DropForeignKey(
                name: "FK_ShiftAssignments_Site_SiteId",
                table: "ShiftAssignments");

            migrationBuilder.DropForeignKey(
                name: "FK_ShiftHandovers_Site_SiteId",
                table: "ShiftHandovers");

            migrationBuilder.DropForeignKey(
                name: "FK_StaffMembers_Site_SiteId",
                table: "StaffMembers");

            migrationBuilder.DropForeignKey(
                name: "FK_Supervisorvisits_Site_SiteId",
                table: "Supervisorvisits");

            migrationBuilder.DropForeignKey(
                name: "FK_Visitors_Site_SiteId",
                table: "Visitors");

            migrationBuilder.RenameColumn(
                name: "SiteId",
                table: "Visitors",
                newName: "PropertyId");

            migrationBuilder.RenameIndex(
                name: "IX_Visitors_SiteId",
                table: "Visitors",
                newName: "IX_Visitors_PropertyId");

            migrationBuilder.RenameColumn(
                name: "AssignedSite",
                table: "Users",
                newName: "AssignedProperty");

            migrationBuilder.RenameColumn(
                name: "SiteId",
                table: "Supervisorvisits",
                newName: "PropertyId");

            migrationBuilder.RenameColumn(
                name: "IsSiteSatisfactory",
                table: "Supervisorvisits",
                newName: "IsPropertySatisfactory");

            migrationBuilder.RenameIndex(
                name: "IX_Supervisorvisits_SiteId",
                table: "Supervisorvisits",
                newName: "IX_Supervisorvisits_PropertyId");

            migrationBuilder.RenameColumn(
                name: "SiteId",
                table: "StaffMembers",
                newName: "PropertyId");

            migrationBuilder.RenameIndex(
                name: "IX_StaffMembers_SiteId",
                table: "StaffMembers",
                newName: "IX_StaffMembers_PropertyId");

            migrationBuilder.RenameColumn(
                name: "SiteStatus",
                table: "ShiftHandovers",
                newName: "PropertyStatus");

            migrationBuilder.RenameColumn(
                name: "SiteId",
                table: "ShiftHandovers",
                newName: "PropertyId");

            migrationBuilder.RenameIndex(
                name: "IX_ShiftHandovers_SiteId_ShiftEndUtc",
                table: "ShiftHandovers",
                newName: "IX_ShiftHandovers_PropertyId_ShiftEndUtc");

            migrationBuilder.RenameColumn(
                name: "SiteId",
                table: "ShiftAssignments",
                newName: "PropertyId");

            migrationBuilder.RenameIndex(
                name: "IX_ShiftAssignments_SiteId",
                table: "ShiftAssignments",
                newName: "IX_ShiftAssignments_PropertyId");

            migrationBuilder.RenameIndex(
                name: "IX_ShiftAssignments_OrganizationId_SiteId_Date_ShiftName",
                table: "ShiftAssignments",
                newName: "IX_ShiftAssignments_OrganizationId_PropertyId_Date_ShiftName");

            migrationBuilder.RenameColumn(
                name: "SiteId",
                table: "PatrolRoutes",
                newName: "PropertyId");

            migrationBuilder.RenameIndex(
                name: "IX_PatrolRoutes_SiteId_IsActive",
                table: "PatrolRoutes",
                newName: "IX_PatrolRoutes_PropertyId_IsActive");

            migrationBuilder.RenameColumn(
                name: "SiteId",
                table: "PatrolRounds",
                newName: "PropertyId");

            migrationBuilder.RenameIndex(
                name: "IX_PatrolRounds_SiteId_StartedAt",
                table: "PatrolRounds",
                newName: "IX_PatrolRounds_PropertyId_StartedAt");

            migrationBuilder.RenameColumn(
                name: "SiteId",
                table: "PatrolCheckpoints",
                newName: "PropertyId");

            migrationBuilder.RenameIndex(
                name: "IX_PatrolCheckpoints_SiteId_IsActive_SortOrder",
                table: "PatrolCheckpoints",
                newName: "IX_PatrolCheckpoints_PropertyId_IsActive_SortOrder");

            migrationBuilder.RenameColumn(
                name: "SiteId",
                table: "GuardRequirementRequests",
                newName: "PropertyId");

            migrationBuilder.RenameIndex(
                name: "IX_GuardRequirementRequests_SiteId",
                table: "GuardRequirementRequests",
                newName: "IX_GuardRequirementRequests_PropertyId");

            migrationBuilder.RenameColumn(
                name: "SiteId",
                table: "EmergencyExitRequests",
                newName: "PropertyId");

            migrationBuilder.RenameIndex(
                name: "IX_EmergencyExitRequests_SiteId",
                table: "EmergencyExitRequests",
                newName: "IX_EmergencyExitRequests_PropertyId");

            migrationBuilder.RenameColumn(
                name: "SiteId",
                table: "DigitalOB",
                newName: "PropertyId");

            migrationBuilder.RenameIndex(
                name: "IX_DigitalOB_SiteId",
                table: "DigitalOB",
                newName: "IX_DigitalOB_PropertyId");

            migrationBuilder.RenameColumn(
                name: "SiteId",
                table: "ClientInvitations",
                newName: "PropertyId");

            migrationBuilder.RenameColumn(
                name: "SiteId",
                table: "ClientComplaints",
                newName: "PropertyId");

            migrationBuilder.RenameColumn(
                name: "SiteChangeReason",
                table: "ClientComplaints",
                newName: "PropertyChangeReason");

            migrationBuilder.RenameIndex(
                name: "IX_ClientComplaints_SiteId",
                table: "ClientComplaints",
                newName: "IX_ClientComplaints_PropertyId");

            migrationBuilder.RenameColumn(
                name: "SiteId",
                table: "Attendance",
                newName: "PropertyId");

            migrationBuilder.RenameIndex(
                name: "IX_Attendance_SiteId",
                table: "Attendance",
                newName: "IX_Attendance_PropertyId");

            migrationBuilder.AddColumn<int>(
                name: "DayGuardsRequired",
                table: "Properties",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<double>(
                name: "GeofenceBufferMeters",
                table: "Properties",
                type: "float",
                nullable: false,
                defaultValue: 50.0);

            migrationBuilder.AddColumn<double>(
                name: "GeofenceRadiusMeters",
                table: "Properties",
                type: "float",
                nullable: false,
                defaultValue: 100.0);

            migrationBuilder.AddColumn<double>(
                name: "Latitude",
                table: "Properties",
                type: "float",
                nullable: false,
                defaultValue: 0.0);

            migrationBuilder.AddColumn<double>(
                name: "Longitude",
                table: "Properties",
                type: "float",
                nullable: false,
                defaultValue: 0.0);

            migrationBuilder.AddColumn<int>(
                name: "NightGuardsRequired",
                table: "Properties",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "SupervisorUserId",
                table: "Properties",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PropertyChangeRequests",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ClientUserId = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    ClientUserPk = table.Column<int>(type: "int", nullable: false),
                    OrganizationId = table.Column<int>(type: "int", nullable: true),
                    FromPropertyId = table.Column<int>(type: "int", nullable: true),
                    ToPropertyId = table.Column<int>(type: "int", nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ReviewedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    ReviewedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ReviewNote = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CompletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PropertyChangeRequests", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PropertyChangeRequests_Properties_FromPropertyId",
                        column: x => x.FromPropertyId,
                        principalTable: "Properties",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PropertyChangeRequests_Properties_ToPropertyId",
                        column: x => x.ToPropertyId,
                        principalTable: "Properties",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "PropertyHandoverItems",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizationId = table.Column<int>(type: "int", nullable: false),
                    PropertyId = table.Column<int>(type: "int", nullable: true),
                    Name = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    Quantity = table.Column<int>(type: "int", nullable: true),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PropertyHandoverItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PropertyHandoverItems_Properties_PropertyId",
                        column: x => x.PropertyId,
                        principalTable: "Properties",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PropertyInspectionItems",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizationId = table.Column<int>(type: "int", nullable: false),
                    PropertyId = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PropertyInspectionItems", x => x.Id);
                });

            // ---- 1. map every Site to a Property (one row per site, nothing dropped until the very end) ----
            migrationBuilder.Sql(Dyn("""
                IF OBJECT_ID(N'[Site]', N'U') IS NOT NULL
                BEGIN
                    IF OBJECT_ID(N'[__SiteMap]', N'U') IS NOT NULL DROP TABLE [__SiteMap];
                    CREATE TABLE [__SiteMap] (
                        [SiteId] int NOT NULL PRIMARY KEY,
                        [PropertyId] int NULL,
                        [OrganizationId] int NULL,
                        [ParentPropertyId] int NULL,
                        [IsMerge] bit NOT NULL DEFAULT 0);
                END
                """));

            migrationBuilder.Sql(Dyn("""
                IF OBJECT_ID(N'[__SiteMap]', N'U') IS NOT NULL
                BEGIN
                    INSERT INTO [__SiteMap] ([SiteId], [OrganizationId], [ParentPropertyId])
                    SELECT s.[Id], COALESCE(s.[OrganizationId], z.[OrganizationId], p.[OrganizationId]), p.[Id]
                    FROM [Site] s
                    LEFT JOIN [Zones] z ON z.[Id] = s.[ZoneId]
                    LEFT JOIN [Properties] p ON p.[Id] = s.[PropertyId];

                    IF EXISTS (SELECT 1 FROM [__SiteMap] WHERE [OrganizationId] IS NULL)
                        THROW 51001, N'PropertyIsTheSite: a Site has no organisation and none can be derived from its zone or property. Fix or remove that site, then run the migration again.', 1;

                    -- a site that was linked to an existing property is merged into it (the lowest site id per property); further sites of the same property become new properties
                    ;WITH r AS (
                        SELECT m.[SiteId], ROW_NUMBER() OVER (PARTITION BY m.[ParentPropertyId] ORDER BY m.[SiteId]) AS rn
                        FROM [__SiteMap] m WHERE m.[ParentPropertyId] IS NOT NULL)
                    UPDATE m SET m.[IsMerge] = 1, m.[PropertyId] = m.[ParentPropertyId]
                    FROM [__SiteMap] m JOIN r ON r.[SiteId] = m.[SiteId] WHERE r.rn = 1;
                END
                """));

            // ---- 2. per-organisation "Unclassified / General" type for the properties that are born from a site ----
            migrationBuilder.Sql(Dyn("""
                IF OBJECT_ID(N'[__SiteMap]', N'U') IS NOT NULL
                BEGIN
                    INSERT INTO [PropertyTypes] ([OrganizationId], [Name])
                    SELECT DISTINCT m.[OrganizationId], N'Unclassified'
                    FROM [__SiteMap] m
                    WHERE m.[PropertyId] IS NULL
                      AND NOT EXISTS (SELECT 1 FROM [PropertyTypes] t WHERE t.[OrganizationId] = m.[OrganizationId] AND t.[Name] = N'Unclassified');

                    INSERT INTO [PropertySubTypes] ([OrganizationId], [PropertyTypeId], [Name], [IsActive])
                    SELECT t.[OrganizationId], t.[Id], N'General', 1
                    FROM [PropertyTypes] t
                    WHERE t.[Name] = N'Unclassified'
                      AND t.[OrganizationId] IN (SELECT [OrganizationId] FROM [__SiteMap] WHERE [PropertyId] IS NULL)
                      AND NOT EXISTS (SELECT 1 FROM [PropertySubTypes] st WHERE st.[PropertyTypeId] = t.[Id] AND st.[Name] = N'General');
                END
                """));

            // ---- 3. merge into existing properties, then insert the new ones (matched back to their site by id, so duplicate names are safe) ----
            migrationBuilder.Sql(Dyn("""
                IF OBJECT_ID(N'[__SiteMap]', N'U') IS NOT NULL
                BEGIN
                    UPDATE p SET
                        p.[Latitude] = s.[Latitude], p.[Longitude] = s.[Longitude],
                        p.[GeofenceRadiusMeters] = s.[GeofenceRadiusMeters], p.[GeofenceBufferMeters] = s.[GeofenceBufferMeters],
                        p.[DayGuardsRequired] = s.[DayGuardsRequired], p.[NightGuardsRequired] = s.[NightGuardsRequired],
                        p.[SupervisorUserId] = s.[SupervisorUserId],
                        p.[Address] = COALESCE(NULLIF(p.[Address], N''), LEFT(s.[Address], 300)),
                        p.[ZoneId] = COALESCE(s.[ZoneId], p.[ZoneId]),
                        p.[RegionId] = COALESCE(z.[RegionId], p.[RegionId]),
                        p.[ClientUserId] = COALESCE(p.[ClientUserId], CASE WHEN s.[ClientUserId] > 0 AND EXISTS (SELECT 1 FROM [Users] u WHERE u.[Id] = s.[ClientUserId]) THEN s.[ClientUserId] END)
                    FROM [Properties] p
                    JOIN [__SiteMap] m ON m.[PropertyId] = p.[Id] AND m.[IsMerge] = 1
                    JOIN [Site] s ON s.[Id] = m.[SiteId]
                    LEFT JOIN [Zones] z ON z.[Id] = s.[ZoneId];
                END
                """));

            migrationBuilder.Sql(Dyn("""
                IF OBJECT_ID(N'[__SiteMap]', N'U') IS NOT NULL
                BEGIN
                    DECLARE @new TABLE ([SiteId] int NOT NULL PRIMARY KEY, [PropertyId] int NOT NULL);

                    MERGE INTO [Properties] AS tgt
                    USING (
                        SELECT s.[Id] AS SiteId, m.[OrganizationId] AS OrganizationId,
                               LEFT(s.[Name], 150) AS Name, LEFT(s.[Address], 300) AS Address,
                               CASE WHEN s.[ClientUserId] > 0 AND EXISTS (SELECT 1 FROM [Users] u WHERE u.[Id] = s.[ClientUserId]) THEN s.[ClientUserId] END AS ClientUserId,
                               CASE WHEN par.[OrganizationId] = m.[OrganizationId] THEN par.[PropertyTypeId] ELSE ut.[Id] END AS PropertyTypeId,
                               CASE WHEN par.[OrganizationId] = m.[OrganizationId] THEN par.[PropertySubTypeId] ELSE us.[Id] END AS PropertySubTypeId,
                               s.[ZoneId] AS ZoneId, COALESCE(z.[RegionId], par.[RegionId]) AS RegionId,
                               s.[Latitude] AS Latitude, s.[Longitude] AS Longitude,
                               s.[GeofenceRadiusMeters] AS GeofenceRadiusMeters, s.[GeofenceBufferMeters] AS GeofenceBufferMeters,
                               s.[DayGuardsRequired] AS DayGuardsRequired, s.[NightGuardsRequired] AS NightGuardsRequired,
                               s.[SupervisorUserId] AS SupervisorUserId
                        FROM [Site] s
                        JOIN [__SiteMap] m ON m.[SiteId] = s.[Id] AND m.[PropertyId] IS NULL
                        LEFT JOIN [Zones] z ON z.[Id] = s.[ZoneId]
                        LEFT JOIN [Properties] par ON par.[Id] = m.[ParentPropertyId]
                        JOIN [PropertyTypes] ut ON ut.[OrganizationId] = m.[OrganizationId] AND ut.[Name] = N'Unclassified'
                        JOIN [PropertySubTypes] us ON us.[PropertyTypeId] = ut.[Id] AND us.[Name] = N'General'
                    ) AS src ON 1 = 0
                    WHEN NOT MATCHED THEN
                        INSERT ([OrganizationId], [Name], [PropertyTypeId], [PropertySubTypeId], [Address], [ClientUserId], [IsActive], [CreatedAt], [IsLoginEnabled],
                                [RegionId], [ZoneId], [Latitude], [Longitude], [GeofenceRadiusMeters], [GeofenceBufferMeters], [DayGuardsRequired], [NightGuardsRequired], [SupervisorUserId])
                        VALUES (src.OrganizationId, src.Name, src.PropertyTypeId, src.PropertySubTypeId, src.Address, src.ClientUserId, 1, SYSUTCDATETIME(), 0,
                                src.RegionId, src.ZoneId, src.Latitude, src.Longitude, src.GeofenceRadiusMeters, src.GeofenceBufferMeters, src.DayGuardsRequired, src.NightGuardsRequired, src.SupervisorUserId)
                    OUTPUT src.SiteId, inserted.[Id] INTO @new;

                    UPDATE m SET m.[PropertyId] = n.[PropertyId] FROM [__SiteMap] m JOIN @new n ON n.[SiteId] = m.[SiteId];

                    IF EXISTS (SELECT 1 FROM [__SiteMap] WHERE [PropertyId] IS NULL) OR (SELECT COUNT(*) FROM [__SiteMap]) <> (SELECT COUNT(*) FROM [Site])
                        THROW 51002, N'PropertyIsTheSite: not every site could be turned into a property. Nothing was changed.', 1;
                END
                """));

            // ---- 4. repoint the child rows: old site id -> new property id (two steps through negatives so ids can never collide) ----
            foreach (var table in new[] { "Attendance", "ClientComplaints", "ClientInvitations", "DigitalOB", "EmergencyExitRequests", "GuardRequirementRequests",
                                          "PatrolCheckpoints", "PatrolRounds", "PatrolRoutes", "ShiftAssignments", "ShiftHandovers", "StaffMembers", "Supervisorvisits", "Visitors" })
            {
                migrationBuilder.Sql(Dyn($"""
                    IF OBJECT_ID(N'[__SiteMap]', N'U') IS NOT NULL
                    BEGIN
                        UPDATE t SET t.[PropertyId] = -m.[PropertyId] FROM [{table}] t JOIN [__SiteMap] m ON m.[SiteId] = t.[PropertyId];
                        UPDATE [{table}] SET [PropertyId] = NULL WHERE [PropertyId] > 0;
                        UPDATE [{table}] SET [PropertyId] = -[PropertyId] WHERE [PropertyId] < 0;
                    END
                    """));
            }

            // ---- 5. copy the three site tables into their property twins (same Ids), repointing the site columns ----
            migrationBuilder.Sql(Dyn("""
                IF OBJECT_ID(N'[__SiteMap]', N'U') IS NOT NULL AND OBJECT_ID(N'[SiteChangeRequests]', N'U') IS NOT NULL
                BEGIN
                    SET IDENTITY_INSERT [PropertyChangeRequests] ON;
                    INSERT INTO [PropertyChangeRequests] ([Id], [ClientUserId], [ClientUserPk], [OrganizationId], [FromPropertyId], [ToPropertyId], [Reason], [Status], [CreatedAt], [ReviewedBy], [ReviewedAt], [ReviewNote], [CompletedAt])
                    SELECT r.[Id], r.[ClientUserId], r.[ClientUserPk], r.[OrganizationId], mf.[PropertyId], mt.[PropertyId], r.[Reason], r.[Status], r.[CreatedAt], r.[ReviewedBy], r.[ReviewedAt], r.[ReviewNote], r.[CompletedAt]
                    FROM [SiteChangeRequests] r
                    LEFT JOIN [__SiteMap] mf ON mf.[SiteId] = r.[FromSiteId]
                    LEFT JOIN [__SiteMap] mt ON mt.[SiteId] = r.[ToSiteId];
                    SET IDENTITY_INSERT [PropertyChangeRequests] OFF;
                END
                """));

            migrationBuilder.Sql(Dyn("""
                IF OBJECT_ID(N'[__SiteMap]', N'U') IS NOT NULL AND OBJECT_ID(N'[SiteHandoverItems]', N'U') IS NOT NULL
                BEGIN
                    SET IDENTITY_INSERT [PropertyHandoverItems] ON;
                    INSERT INTO [PropertyHandoverItems] ([Id], [OrganizationId], [PropertyId], [Name], [Quantity], [SortOrder], [IsActive], [CreatedAt])
                    SELECT h.[Id], h.[OrganizationId], m.[PropertyId], h.[Name], h.[Quantity], h.[SortOrder], h.[IsActive], h.[CreatedAt]
                    FROM [SiteHandoverItems] h
                    LEFT JOIN [__SiteMap] m ON m.[SiteId] = h.[SiteId];
                    SET IDENTITY_INSERT [PropertyHandoverItems] OFF;
                END
                """));

            migrationBuilder.Sql(Dyn("""
                IF OBJECT_ID(N'[__SiteMap]', N'U') IS NOT NULL AND OBJECT_ID(N'[SiteInspectionItems]', N'U') IS NOT NULL
                BEGIN
                    -- a checklist item for one site goes to that site's property; an item for "all sites of a property" (SiteId NULL) stays with that property
                    SET IDENTITY_INSERT [PropertyInspectionItems] ON;
                    INSERT INTO [PropertyInspectionItems] ([Id], [OrganizationId], [PropertyId], [Name], [SortOrder], [IsActive], [CreatedAt])
                    SELECT i.[Id], i.[OrganizationId], COALESCE(m.[PropertyId], i.[PropertyId]), i.[Name], i.[SortOrder], i.[IsActive], i.[CreatedAt]
                    FROM [SiteInspectionItems] i
                    LEFT JOIN [__SiteMap] m ON m.[SiteId] = i.[SiteId];
                    SET IDENTITY_INSERT [PropertyInspectionItems] OFF;
                END
                """));

            // ---- 6. text values that were persisted with the old names ----
            migrationBuilder.Sql(Dyn("""
                IF OBJECT_ID(N'[__SiteMap]', N'U') IS NOT NULL
                BEGIN
                    UPDATE [AuditLogs] SET [Category] = N'Property' WHERE [Category] = N'Site';
                    UPDATE [AdminNotifications] SET [Type] = N'PropertyCreated' WHERE [Type] = N'SiteCreated';
                    UPDATE [AdminNotifications] SET [Type] = N'PropertyChangeRequested' WHERE [Type] = N'SiteChangeRequested';
                    UPDATE [UserNotifications] SET [Type] = N'PropertyAssignment' WHERE [Type] = N'SiteAssignment';

                    UPDATE n SET n.[Link] = N'/Admin/Properties#site-' + CAST(m.[PropertyId] AS nvarchar(20))
                    FROM [AdminNotifications] n JOIN [__SiteMap] m ON n.[Link] = N'/Admin/Sites#site-' + CAST(m.[SiteId] AS nvarchar(20));
                    UPDATE [AdminNotifications] SET [Link] = REPLACE([Link], N'/Admin/Sites', N'/Admin/Properties') WHERE [Link] LIKE N'/Admin/Sites%';
                    UPDATE [UserNotifications] SET [Link] = REPLACE([Link], N'/Admin/Sites', N'/Admin/Properties') WHERE [Link] LIKE N'/Admin/Sites%';

                    -- saved report filters: {"SiteId":14,...} -> {"PropertyId":<new id>,...}
                    UPDATE r SET r.[FiltersJson] = REPLACE(REPLACE(r.[FiltersJson],
                            N'"SiteId":' + CAST(m.[SiteId] AS nvarchar(20)) + N',', N'"PropertyId":' + CAST(m.[PropertyId] AS nvarchar(20)) + N','),
                            N'"SiteId":' + CAST(m.[SiteId] AS nvarchar(20)) + N'}', N'"PropertyId":' + CAST(m.[PropertyId] AS nvarchar(20)) + N'}')
                    FROM [SavedReports] r
                    JOIN [__SiteMap] m ON r.[FiltersJson] LIKE N'%"SiteId":' + CAST(m.[SiteId] AS nvarchar(20)) + N'[,}]%';
                    UPDATE [SavedReports] SET [FiltersJson] = REPLACE([FiltersJson], N'"SiteId":', N'"PropertyId":') WHERE [FiltersJson] LIKE N'%"SiteId":%';
                END
                """));


            migrationBuilder.CreateIndex(
                name: "IX_Properties_SupervisorUserId",
                table: "Properties",
                column: "SupervisorUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PropertyChangeRequests_FromPropertyId",
                table: "PropertyChangeRequests",
                column: "FromPropertyId");

            migrationBuilder.CreateIndex(
                name: "IX_PropertyChangeRequests_ToPropertyId",
                table: "PropertyChangeRequests",
                column: "ToPropertyId");

            migrationBuilder.CreateIndex(
                name: "IX_PropertyHandoverItems_OrganizationId_PropertyId_SortOrder",
                table: "PropertyHandoverItems",
                columns: new[] { "OrganizationId", "PropertyId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_PropertyHandoverItems_PropertyId",
                table: "PropertyHandoverItems",
                column: "PropertyId");

            migrationBuilder.CreateIndex(
                name: "IX_PropertyInspectionItems_OrganizationId_PropertyId_SortOrder",
                table: "PropertyInspectionItems",
                columns: new[] { "OrganizationId", "PropertyId", "SortOrder" });

            migrationBuilder.DropTable(
                name: "SiteChangeRequests");

            migrationBuilder.DropTable(
                name: "SiteHandoverItems");

            migrationBuilder.DropTable(
                name: "SiteInspectionItems");

            migrationBuilder.DropTable(
                name: "Site");

            migrationBuilder.AddForeignKey(
                name: "FK_Attendance_Properties_PropertyId",
                table: "Attendance",
                column: "PropertyId",
                principalTable: "Properties",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_ClientComplaints_Properties_PropertyId",
                table: "ClientComplaints",
                column: "PropertyId",
                principalTable: "Properties",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_DigitalOB_Properties_PropertyId",
                table: "DigitalOB",
                column: "PropertyId",
                principalTable: "Properties",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_EmergencyExitRequests_Properties_PropertyId",
                table: "EmergencyExitRequests",
                column: "PropertyId",
                principalTable: "Properties",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_GuardRequirementRequests_Properties_PropertyId",
                table: "GuardRequirementRequests",
                column: "PropertyId",
                principalTable: "Properties",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_PatrolCheckpoints_Properties_PropertyId",
                table: "PatrolCheckpoints",
                column: "PropertyId",
                principalTable: "Properties",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_PatrolRounds_Properties_PropertyId",
                table: "PatrolRounds",
                column: "PropertyId",
                principalTable: "Properties",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_PatrolRoutes_Properties_PropertyId",
                table: "PatrolRoutes",
                column: "PropertyId",
                principalTable: "Properties",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Properties_Users_SupervisorUserId",
                table: "Properties",
                column: "SupervisorUserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_ShiftAssignments_Properties_PropertyId",
                table: "ShiftAssignments",
                column: "PropertyId",
                principalTable: "Properties",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_ShiftHandovers_Properties_PropertyId",
                table: "ShiftHandovers",
                column: "PropertyId",
                principalTable: "Properties",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_StaffMembers_Properties_PropertyId",
                table: "StaffMembers",
                column: "PropertyId",
                principalTable: "Properties",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_Supervisorvisits_Properties_PropertyId",
                table: "Supervisorvisits",
                column: "PropertyId",
                principalTable: "Properties",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_Visitors_Properties_PropertyId",
                table: "Visitors",
                column: "PropertyId",
                principalTable: "Properties",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.Sql("IF OBJECT_ID(N'[__SiteMap]', N'U') IS NOT NULL DROP TABLE [__SiteMap];");
        }

        /// <summary>
        /// Structure + data rollback: recreates [Site] with one site per property (same Id, so every child PropertyId stays valid as a SiteId), and copies the change request / handover / inspection items back.
        /// Merged properties keep their values. Text labels (audit category, notification types) are not reverted. The pre-migration database backup is the exact way back.
        /// </summary>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Attendance_Properties_PropertyId",
                table: "Attendance");

            migrationBuilder.DropForeignKey(
                name: "FK_ClientComplaints_Properties_PropertyId",
                table: "ClientComplaints");

            migrationBuilder.DropForeignKey(
                name: "FK_DigitalOB_Properties_PropertyId",
                table: "DigitalOB");

            migrationBuilder.DropForeignKey(
                name: "FK_EmergencyExitRequests_Properties_PropertyId",
                table: "EmergencyExitRequests");

            migrationBuilder.DropForeignKey(
                name: "FK_GuardRequirementRequests_Properties_PropertyId",
                table: "GuardRequirementRequests");

            migrationBuilder.DropForeignKey(
                name: "FK_PatrolCheckpoints_Properties_PropertyId",
                table: "PatrolCheckpoints");

            migrationBuilder.DropForeignKey(
                name: "FK_PatrolRounds_Properties_PropertyId",
                table: "PatrolRounds");

            migrationBuilder.DropForeignKey(
                name: "FK_PatrolRoutes_Properties_PropertyId",
                table: "PatrolRoutes");

            migrationBuilder.DropForeignKey(
                name: "FK_Properties_Users_SupervisorUserId",
                table: "Properties");

            migrationBuilder.DropForeignKey(
                name: "FK_ShiftAssignments_Properties_PropertyId",
                table: "ShiftAssignments");

            migrationBuilder.DropForeignKey(
                name: "FK_ShiftHandovers_Properties_PropertyId",
                table: "ShiftHandovers");

            migrationBuilder.DropForeignKey(
                name: "FK_StaffMembers_Properties_PropertyId",
                table: "StaffMembers");

            migrationBuilder.DropForeignKey(
                name: "FK_Supervisorvisits_Properties_PropertyId",
                table: "Supervisorvisits");

            migrationBuilder.DropForeignKey(
                name: "FK_Visitors_Properties_PropertyId",
                table: "Visitors");

            migrationBuilder.RenameColumn(
                name: "PropertyId",
                table: "Visitors",
                newName: "SiteId");

            migrationBuilder.RenameIndex(
                name: "IX_Visitors_PropertyId",
                table: "Visitors",
                newName: "IX_Visitors_SiteId");

            migrationBuilder.RenameColumn(
                name: "AssignedProperty",
                table: "Users",
                newName: "AssignedSite");

            migrationBuilder.RenameColumn(
                name: "PropertyId",
                table: "Supervisorvisits",
                newName: "SiteId");

            migrationBuilder.RenameColumn(
                name: "IsPropertySatisfactory",
                table: "Supervisorvisits",
                newName: "IsSiteSatisfactory");

            migrationBuilder.RenameIndex(
                name: "IX_Supervisorvisits_PropertyId",
                table: "Supervisorvisits",
                newName: "IX_Supervisorvisits_SiteId");

            migrationBuilder.RenameColumn(
                name: "PropertyId",
                table: "StaffMembers",
                newName: "SiteId");

            migrationBuilder.RenameIndex(
                name: "IX_StaffMembers_PropertyId",
                table: "StaffMembers",
                newName: "IX_StaffMembers_SiteId");

            migrationBuilder.RenameColumn(
                name: "PropertyStatus",
                table: "ShiftHandovers",
                newName: "SiteStatus");

            migrationBuilder.RenameColumn(
                name: "PropertyId",
                table: "ShiftHandovers",
                newName: "SiteId");

            migrationBuilder.RenameIndex(
                name: "IX_ShiftHandovers_PropertyId_ShiftEndUtc",
                table: "ShiftHandovers",
                newName: "IX_ShiftHandovers_SiteId_ShiftEndUtc");

            migrationBuilder.RenameColumn(
                name: "PropertyId",
                table: "ShiftAssignments",
                newName: "SiteId");

            migrationBuilder.RenameIndex(
                name: "IX_ShiftAssignments_PropertyId",
                table: "ShiftAssignments",
                newName: "IX_ShiftAssignments_SiteId");

            migrationBuilder.RenameIndex(
                name: "IX_ShiftAssignments_OrganizationId_PropertyId_Date_ShiftName",
                table: "ShiftAssignments",
                newName: "IX_ShiftAssignments_OrganizationId_SiteId_Date_ShiftName");

            migrationBuilder.RenameColumn(
                name: "PropertyId",
                table: "PatrolRoutes",
                newName: "SiteId");

            migrationBuilder.RenameIndex(
                name: "IX_PatrolRoutes_PropertyId_IsActive",
                table: "PatrolRoutes",
                newName: "IX_PatrolRoutes_SiteId_IsActive");

            migrationBuilder.RenameColumn(
                name: "PropertyId",
                table: "PatrolRounds",
                newName: "SiteId");

            migrationBuilder.RenameIndex(
                name: "IX_PatrolRounds_PropertyId_StartedAt",
                table: "PatrolRounds",
                newName: "IX_PatrolRounds_SiteId_StartedAt");

            migrationBuilder.RenameColumn(
                name: "PropertyId",
                table: "PatrolCheckpoints",
                newName: "SiteId");

            migrationBuilder.RenameIndex(
                name: "IX_PatrolCheckpoints_PropertyId_IsActive_SortOrder",
                table: "PatrolCheckpoints",
                newName: "IX_PatrolCheckpoints_SiteId_IsActive_SortOrder");

            migrationBuilder.RenameColumn(
                name: "PropertyId",
                table: "GuardRequirementRequests",
                newName: "SiteId");

            migrationBuilder.RenameIndex(
                name: "IX_GuardRequirementRequests_PropertyId",
                table: "GuardRequirementRequests",
                newName: "IX_GuardRequirementRequests_SiteId");

            migrationBuilder.RenameColumn(
                name: "PropertyId",
                table: "EmergencyExitRequests",
                newName: "SiteId");

            migrationBuilder.RenameIndex(
                name: "IX_EmergencyExitRequests_PropertyId",
                table: "EmergencyExitRequests",
                newName: "IX_EmergencyExitRequests_SiteId");

            migrationBuilder.RenameColumn(
                name: "PropertyId",
                table: "DigitalOB",
                newName: "SiteId");

            migrationBuilder.RenameIndex(
                name: "IX_DigitalOB_PropertyId",
                table: "DigitalOB",
                newName: "IX_DigitalOB_SiteId");

            migrationBuilder.RenameColumn(
                name: "PropertyId",
                table: "ClientInvitations",
                newName: "SiteId");

            migrationBuilder.RenameColumn(
                name: "PropertyId",
                table: "ClientComplaints",
                newName: "SiteId");

            migrationBuilder.RenameColumn(
                name: "PropertyChangeReason",
                table: "ClientComplaints",
                newName: "SiteChangeReason");

            migrationBuilder.RenameIndex(
                name: "IX_ClientComplaints_PropertyId",
                table: "ClientComplaints",
                newName: "IX_ClientComplaints_SiteId");

            migrationBuilder.RenameColumn(
                name: "PropertyId",
                table: "Attendance",
                newName: "SiteId");

            migrationBuilder.RenameIndex(
                name: "IX_Attendance_PropertyId",
                table: "Attendance",
                newName: "IX_Attendance_SiteId");

            migrationBuilder.CreateTable(
                name: "Site",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizationId = table.Column<int>(type: "int", nullable: true),
                    PropertyId = table.Column<int>(type: "int", nullable: true),
                    SupervisorUserId = table.Column<int>(type: "int", nullable: true),
                    ZoneId = table.Column<int>(type: "int", nullable: true),
                    Address = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ClientUserId = table.Column<int>(type: "int", nullable: false),
                    DayGuardsRequired = table.Column<int>(type: "int", nullable: false),
                    GeofenceBufferMeters = table.Column<double>(type: "float", nullable: false),
                    GeofenceRadiusMeters = table.Column<double>(type: "float", nullable: false),
                    Latitude = table.Column<double>(type: "float", nullable: false),
                    Longitude = table.Column<double>(type: "float", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    NightGuardsRequired = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Site", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Site_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_Site_Properties_PropertyId",
                        column: x => x.PropertyId,
                        principalTable: "Properties",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Site_Users_SupervisorUserId",
                        column: x => x.SupervisorUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_Site_Zones_ZoneId",
                        column: x => x.ZoneId,
                        principalTable: "Zones",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "SiteInspectionItems",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    OrganizationId = table.Column<int>(type: "int", nullable: false),
                    PropertyId = table.Column<int>(type: "int", nullable: false),
                    SiteId = table.Column<int>(type: "int", nullable: true),
                    SortOrder = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SiteInspectionItems", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SiteChangeRequests",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    FromSiteId = table.Column<int>(type: "int", nullable: true),
                    ToSiteId = table.Column<int>(type: "int", nullable: true),
                    ClientUserId = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    ClientUserPk = table.Column<int>(type: "int", nullable: false),
                    CompletedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    OrganizationId = table.Column<int>(type: "int", nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    ReviewNote = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    ReviewedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ReviewedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SiteChangeRequests", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SiteChangeRequests_Site_FromSiteId",
                        column: x => x.FromSiteId,
                        principalTable: "Site",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SiteChangeRequests_Site_ToSiteId",
                        column: x => x.ToSiteId,
                        principalTable: "Site",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "SiteHandoverItems",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SiteId = table.Column<int>(type: "int", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    OrganizationId = table.Column<int>(type: "int", nullable: false),
                    Quantity = table.Column<int>(type: "int", nullable: true),
                    SortOrder = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SiteHandoverItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SiteHandoverItems_Site_SiteId",
                        column: x => x.SiteId,
                        principalTable: "Site",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Site_OrganizationId",
                table: "Site",
                column: "OrganizationId");

            migrationBuilder.CreateIndex(
                name: "IX_Site_PropertyId",
                table: "Site",
                column: "PropertyId");

            migrationBuilder.CreateIndex(
                name: "IX_Site_SupervisorUserId",
                table: "Site",
                column: "SupervisorUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Site_ZoneId",
                table: "Site",
                column: "ZoneId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteChangeRequests_FromSiteId",
                table: "SiteChangeRequests",
                column: "FromSiteId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteChangeRequests_ToSiteId",
                table: "SiteChangeRequests",
                column: "ToSiteId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteHandoverItems_OrganizationId_SiteId_SortOrder",
                table: "SiteHandoverItems",
                columns: new[] { "OrganizationId", "SiteId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_SiteHandoverItems_SiteId",
                table: "SiteHandoverItems",
                column: "SiteId");

            migrationBuilder.CreateIndex(
                name: "IX_SiteInspectionItems_OrganizationId_PropertyId_SiteId_SortOrder",
                table: "SiteInspectionItems",
                columns: new[] { "OrganizationId", "PropertyId", "SiteId", "SortOrder" });

            // ---- data rollback: one Site per Property (same Id), and the three tables copied back ----
            migrationBuilder.Sql(Dyn("""
                SET IDENTITY_INSERT [Site] ON;
                INSERT INTO [Site] ([Id], [Name], [Address], [Latitude], [Longitude], [GeofenceRadiusMeters], [ClientUserId], [OrganizationId], [GeofenceBufferMeters], [ZoneId], [SupervisorUserId], [DayGuardsRequired], [NightGuardsRequired], [PropertyId])
                SELECT p.[Id], p.[Name], ISNULL(p.[Address], N''), p.[Latitude], p.[Longitude], p.[GeofenceRadiusMeters], ISNULL(p.[ClientUserId], 0), p.[OrganizationId], p.[GeofenceBufferMeters], p.[ZoneId], p.[SupervisorUserId], p.[DayGuardsRequired], p.[NightGuardsRequired], p.[Id]
                FROM [Properties] p;
                SET IDENTITY_INSERT [Site] OFF;
                """));

            migrationBuilder.Sql(Dyn("""
                SET IDENTITY_INSERT [SiteChangeRequests] ON;
                INSERT INTO [SiteChangeRequests] ([Id], [ClientUserId], [ClientUserPk], [OrganizationId], [FromSiteId], [ToSiteId], [Reason], [Status], [CreatedAt], [ReviewedBy], [ReviewedAt], [ReviewNote], [CompletedAt])
                SELECT [Id], [ClientUserId], [ClientUserPk], [OrganizationId], [FromPropertyId], [ToPropertyId], [Reason], [Status], [CreatedAt], [ReviewedBy], [ReviewedAt], [ReviewNote], [CompletedAt]
                FROM [PropertyChangeRequests];
                SET IDENTITY_INSERT [SiteChangeRequests] OFF;

                SET IDENTITY_INSERT [SiteHandoverItems] ON;
                INSERT INTO [SiteHandoverItems] ([Id], [OrganizationId], [SiteId], [Name], [Quantity], [SortOrder], [IsActive], [CreatedAt])
                SELECT [Id], [OrganizationId], [PropertyId], [Name], [Quantity], [SortOrder], [IsActive], [CreatedAt]
                FROM [PropertyHandoverItems];
                SET IDENTITY_INSERT [SiteHandoverItems] OFF;

                SET IDENTITY_INSERT [SiteInspectionItems] ON;
                INSERT INTO [SiteInspectionItems] ([Id], [OrganizationId], [PropertyId], [SiteId], [Name], [SortOrder], [IsActive], [CreatedAt])
                SELECT [Id], [OrganizationId], [PropertyId], [PropertyId], [Name], [SortOrder], [IsActive], [CreatedAt]
                FROM [PropertyInspectionItems];
                SET IDENTITY_INSERT [SiteInspectionItems] OFF;
                """));


            migrationBuilder.DropTable(
                name: "PropertyChangeRequests");

            migrationBuilder.DropTable(
                name: "PropertyHandoverItems");

            migrationBuilder.DropTable(
                name: "PropertyInspectionItems");

            migrationBuilder.DropIndex(
                name: "IX_Properties_SupervisorUserId",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "DayGuardsRequired",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "GeofenceBufferMeters",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "GeofenceRadiusMeters",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "Latitude",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "Longitude",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "NightGuardsRequired",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "SupervisorUserId",
                table: "Properties");

            migrationBuilder.AddForeignKey(
                name: "FK_Attendance_Site_SiteId",
                table: "Attendance",
                column: "SiteId",
                principalTable: "Site",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_ClientComplaints_Site_SiteId",
                table: "ClientComplaints",
                column: "SiteId",
                principalTable: "Site",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_DigitalOB_Site_SiteId",
                table: "DigitalOB",
                column: "SiteId",
                principalTable: "Site",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_EmergencyExitRequests_Site_SiteId",
                table: "EmergencyExitRequests",
                column: "SiteId",
                principalTable: "Site",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_GuardRequirementRequests_Site_SiteId",
                table: "GuardRequirementRequests",
                column: "SiteId",
                principalTable: "Site",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_PatrolCheckpoints_Site_SiteId",
                table: "PatrolCheckpoints",
                column: "SiteId",
                principalTable: "Site",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_PatrolRounds_Site_SiteId",
                table: "PatrolRounds",
                column: "SiteId",
                principalTable: "Site",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_PatrolRoutes_Site_SiteId",
                table: "PatrolRoutes",
                column: "SiteId",
                principalTable: "Site",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_ShiftAssignments_Site_SiteId",
                table: "ShiftAssignments",
                column: "SiteId",
                principalTable: "Site",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_ShiftHandovers_Site_SiteId",
                table: "ShiftHandovers",
                column: "SiteId",
                principalTable: "Site",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_StaffMembers_Site_SiteId",
                table: "StaffMembers",
                column: "SiteId",
                principalTable: "Site",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_Supervisorvisits_Site_SiteId",
                table: "Supervisorvisits",
                column: "SiteId",
                principalTable: "Site",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_Visitors_Site_SiteId",
                table: "Visitors",
                column: "SiteId",
                principalTable: "Site",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
