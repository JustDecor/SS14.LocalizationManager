using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Localization.Database.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Polls",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Description = table.Column<string>(type: "text", nullable: true),
                    SubjectKey = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    TemplateName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    CreatedBy = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    OptionsJson = table.Column<string>(type: "text", nullable: false),
                    PolicyJson = table.Column<string>(type: "text", nullable: false),
                    OpensAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ClosesAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    ClosedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Polls", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ProgressSnapshots",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TakenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Total = table.Column<int>(type: "integer", nullable: false),
                    Approved = table.Column<int>(type: "integer", nullable: false),
                    Untranslated = table.Column<int>(type: "integer", nullable: false),
                    WithCandidates = table.Column<int>(type: "integer", nullable: false),
                    NeedsReview = table.Column<int>(type: "integer", nullable: false),
                    ProgressPercent = table.Column<decimal>(type: "numeric(5,1)", precision: 5, scale: 1, nullable: false),
                    CommitHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ReportSentAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProgressSnapshots", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Repositories",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    GitUrl = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    Branch = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    LocalePath = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    Role = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    Notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Repositories", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "TranslationDecisions",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    DecisionId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    EntryKey = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    CandidateId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Text = table.Column<string>(type: "text", nullable: false),
                    SourceHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    DecidedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DecidedBy = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Comment = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    PollId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TranslationDecisions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "TranslationTags",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    IsAutomatic = table.Column<bool>(type: "boolean", nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TranslationTags", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PollBallots",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    PollId = table.Column<Guid>(type: "uuid", nullable: false),
                    Sequence = table.Column<int>(type: "integer", nullable: false),
                    VoterId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    OptionIdsJson = table.Column<string>(type: "text", nullable: false),
                    CastAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PollBallots", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PollBallots_Polls_PollId",
                        column: x => x.PollId,
                        principalTable: "Polls",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PollMetadata",
                columns: table => new
                {
                    PollId = table.Column<Guid>(type: "uuid", nullable: false),
                    Key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Value = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PollMetadata", x => new { x.PollId, x.Key });
                    table.ForeignKey(
                        name: "FK_PollMetadata_Polls_PollId",
                        column: x => x.PollId,
                        principalTable: "Polls",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PollResults",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    PollId = table.Column<Guid>(type: "uuid", nullable: false),
                    Sequence = table.Column<int>(type: "integer", nullable: false),
                    ResultJson = table.Column<string>(type: "text", nullable: false),
                    RecordedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PollResults", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PollResults_Polls_PollId",
                        column: x => x.PollId,
                        principalTable: "Polls",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "RepositoryScans",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RepositoryId = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    CommitHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    FinishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Error = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    UnitsRead = table.Column<int>(type: "integer", nullable: false),
                    SyntaxErrors = table.Column<int>(type: "integer", nullable: false),
                    DuplicateKeys = table.Column<int>(type: "integer", nullable: false),
                    MalformedComments = table.Column<int>(type: "integer", nullable: false),
                    Ss14CompatEntries = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RepositoryScans", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RepositoryScans_Repositories_RepositoryId",
                        column: x => x.RepositoryId,
                        principalTable: "Repositories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "LocalizationEntries",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    EntryKey = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    EntryKind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    FluentId = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    AttributeName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    SourceText = table.Column<string>(type: "text", nullable: false),
                    RawSource = table.Column<string>(type: "text", nullable: false),
                    EntryRawSource = table.Column<string>(type: "text", nullable: false),
                    AstJson = table.Column<string>(type: "text", nullable: false),
                    StructureSignature = table.Column<string>(type: "text", nullable: false),
                    SourceHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    RelativeFilePath = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false),
                    StartLine = table.Column<int>(type: "integer", nullable: false),
                    EndLine = table.Column<int>(type: "integer", nullable: false),
                    LeadingComments = table.Column<string>(type: "text", nullable: true),
                    GroupComment = table.Column<string>(type: "text", nullable: true),
                    IsCurrent = table.Column<bool>(type: "boolean", nullable: false),
                    LastSeenScanId = table.Column<int>(type: "integer", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LocalizationEntries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LocalizationEntries_RepositoryScans_LastSeenScanId",
                        column: x => x.LastSeenScanId,
                        principalTable: "RepositoryScans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "EntrySourceRevisions",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    EntryId = table.Column<long>(type: "bigint", nullable: false),
                    SourceHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    SourceText = table.Column<string>(type: "text", nullable: false),
                    RawSource = table.Column<string>(type: "text", nullable: false),
                    AstJson = table.Column<string>(type: "text", nullable: false),
                    StructureSignature = table.Column<string>(type: "text", nullable: false),
                    ScanId = table.Column<int>(type: "integer", nullable: true),
                    CommitHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    RecordedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EntrySourceRevisions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EntrySourceRevisions_LocalizationEntries_EntryId",
                        column: x => x.EntryId,
                        principalTable: "LocalizationEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_EntrySourceRevisions_RepositoryScans_ScanId",
                        column: x => x.ScanId,
                        principalTable: "RepositoryScans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "LocalizationEntryTags",
                columns: table => new
                {
                    EntryId = table.Column<long>(type: "bigint", nullable: false),
                    TagId = table.Column<int>(type: "integer", nullable: false),
                    AddedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    AddedBy = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LocalizationEntryTags", x => new { x.EntryId, x.TagId });
                    table.ForeignKey(
                        name: "FK_LocalizationEntryTags_LocalizationEntries_EntryId",
                        column: x => x.EntryId,
                        principalTable: "LocalizationEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_LocalizationEntryTags_TranslationTags_TagId",
                        column: x => x.TagId,
                        principalTable: "TranslationTags",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ServerTranslationCandidates",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    EntryId = table.Column<long>(type: "bigint", nullable: false),
                    RepositoryId = table.Column<int>(type: "integer", nullable: false),
                    LastSeenScanId = table.Column<int>(type: "integer", nullable: true),
                    Text = table.Column<string>(type: "text", nullable: false),
                    RawSource = table.Column<string>(type: "text", nullable: false),
                    AstJson = table.Column<string>(type: "text", nullable: false),
                    StructureSignature = table.Column<string>(type: "text", nullable: false),
                    TextHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Quality = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    StructureErrors = table.Column<string>(type: "text", nullable: true),
                    CommitHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    RelativeFilePath = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false),
                    StartLine = table.Column<int>(type: "integer", nullable: false),
                    EndLine = table.Column<int>(type: "integer", nullable: false),
                    SourceHashAtImport = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    IsCurrent = table.Column<bool>(type: "boolean", nullable: false),
                    FirstSeenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LastSeenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ServerTranslationCandidates", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ServerTranslationCandidates_LocalizationEntries_EntryId",
                        column: x => x.EntryId,
                        principalTable: "LocalizationEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ServerTranslationCandidates_Repositories_RepositoryId",
                        column: x => x.RepositoryId,
                        principalTable: "Repositories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ServerTranslationCandidates_RepositoryScans_LastSeenScanId",
                        column: x => x.LastSeenScanId,
                        principalTable: "RepositoryScans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EntrySourceRevisions_EntryId_RecordedAt",
                table: "EntrySourceRevisions",
                columns: new[] { "EntryId", "RecordedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_EntrySourceRevisions_ScanId",
                table: "EntrySourceRevisions",
                column: "ScanId");

            migrationBuilder.CreateIndex(
                name: "IX_LocalizationEntries_EntryKey",
                table: "LocalizationEntries",
                column: "EntryKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LocalizationEntries_IsCurrent",
                table: "LocalizationEntries",
                column: "IsCurrent");

            migrationBuilder.CreateIndex(
                name: "IX_LocalizationEntries_LastSeenScanId",
                table: "LocalizationEntries",
                column: "LastSeenScanId");

            migrationBuilder.CreateIndex(
                name: "IX_LocalizationEntryTags_TagId",
                table: "LocalizationEntryTags",
                column: "TagId");

            migrationBuilder.CreateIndex(
                name: "IX_PollBallots_PollId_Sequence",
                table: "PollBallots",
                columns: new[] { "PollId", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PollBallots_PollId_VoterId",
                table: "PollBallots",
                columns: new[] { "PollId", "VoterId" });

            migrationBuilder.CreateIndex(
                name: "IX_PollResults_PollId_Sequence",
                table: "PollResults",
                columns: new[] { "PollId", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Polls_Status",
                table: "Polls",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_Polls_SubjectKey",
                table: "Polls",
                column: "SubjectKey");

            migrationBuilder.CreateIndex(
                name: "IX_ProgressSnapshots_TakenAt",
                table: "ProgressSnapshots",
                column: "TakenAt");

            migrationBuilder.CreateIndex(
                name: "IX_Repositories_Name",
                table: "Repositories",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RepositoryScans_RepositoryId_StartedAt",
                table: "RepositoryScans",
                columns: new[] { "RepositoryId", "StartedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ServerTranslationCandidates_EntryId_RepositoryId",
                table: "ServerTranslationCandidates",
                columns: new[] { "EntryId", "RepositoryId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ServerTranslationCandidates_LastSeenScanId",
                table: "ServerTranslationCandidates",
                column: "LastSeenScanId");

            migrationBuilder.CreateIndex(
                name: "IX_ServerTranslationCandidates_Quality_IsCurrent",
                table: "ServerTranslationCandidates",
                columns: new[] { "Quality", "IsCurrent" });

            migrationBuilder.CreateIndex(
                name: "IX_ServerTranslationCandidates_RepositoryId",
                table: "ServerTranslationCandidates",
                column: "RepositoryId");

            migrationBuilder.CreateIndex(
                name: "IX_ServerTranslationCandidates_TextHash",
                table: "ServerTranslationCandidates",
                column: "TextHash");

            migrationBuilder.CreateIndex(
                name: "IX_TranslationDecisions_DecisionId",
                table: "TranslationDecisions",
                column: "DecisionId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TranslationDecisions_EntryKey",
                table: "TranslationDecisions",
                column: "EntryKey");

            migrationBuilder.CreateIndex(
                name: "IX_TranslationTags_Name",
                table: "TranslationTags",
                column: "Name",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EntrySourceRevisions");

            migrationBuilder.DropTable(
                name: "LocalizationEntryTags");

            migrationBuilder.DropTable(
                name: "PollBallots");

            migrationBuilder.DropTable(
                name: "PollMetadata");

            migrationBuilder.DropTable(
                name: "PollResults");

            migrationBuilder.DropTable(
                name: "ProgressSnapshots");

            migrationBuilder.DropTable(
                name: "ServerTranslationCandidates");

            migrationBuilder.DropTable(
                name: "TranslationDecisions");

            migrationBuilder.DropTable(
                name: "TranslationTags");

            migrationBuilder.DropTable(
                name: "Polls");

            migrationBuilder.DropTable(
                name: "LocalizationEntries");

            migrationBuilder.DropTable(
                name: "RepositoryScans");

            migrationBuilder.DropTable(
                name: "Repositories");
        }
    }
}
