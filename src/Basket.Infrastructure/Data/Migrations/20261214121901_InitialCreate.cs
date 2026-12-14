using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Basket.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:pg_trgm", ",,");

            migrationBuilder.CreateTable(
                name: "AppSettings",
                columns: table => new
                {
                    Key = table.Column<string>(type: "text", nullable: false),
                    Value = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppSettings", x => x.Key);
                });

            migrationBuilder.CreateTable(
                name: "AspNetRoles",
                columns: table => new
                {
                    Id = table.Column<string>(type: "text", nullable: false),
                    Name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    NormalizedName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    ConcurrencyStamp = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetRoles", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AspNetUsers",
                columns: table => new
                {
                    Id = table.Column<string>(type: "text", nullable: false),
                    UserName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    NormalizedUserName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    Email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    NormalizedEmail = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    EmailConfirmed = table.Column<bool>(type: "boolean", nullable: false),
                    PasswordHash = table.Column<string>(type: "text", nullable: true),
                    SecurityStamp = table.Column<string>(type: "text", nullable: true),
                    ConcurrencyStamp = table.Column<string>(type: "text", nullable: true),
                    PhoneNumber = table.Column<string>(type: "text", nullable: true),
                    PhoneNumberConfirmed = table.Column<bool>(type: "boolean", nullable: false),
                    TwoFactorEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    LockoutEnd = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LockoutEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    AccessFailedCount = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetUsers", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CanonicalProducts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    DisplayName = table.Column<string>(type: "text", nullable: false),
                    Category = table.Column<short>(type: "smallint", nullable: false),
                    Unit = table.Column<string>(type: "char(2)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CanonicalProducts", x => x.Id);
                    table.CheckConstraint("CK_CanonicalProducts_Unit", "\"Unit\" IN ('кг', 'л', 'бр', 'оп')");
                });

            migrationBuilder.CreateTable(
                name: "Chains",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "text", nullable: false),
                    IsTest = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Chains", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "GeocodeCache",
                columns: table => new
                {
                    Query = table.Column<string>(type: "text", nullable: false),
                    Lat = table.Column<double>(type: "double precision", nullable: true),
                    Lon = table.Column<double>(type: "double precision", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GeocodeCache", x => x.Query);
                });

            migrationBuilder.CreateTable(
                name: "ImportRuns",
                columns: table => new
                {
                    Day = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<short>(type: "smallint", nullable: false),
                    Attempts = table.Column<short>(type: "smallint", nullable: false),
                    NextAttemptAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Chains = table.Column<int>(type: "integer", nullable: false),
                    Stores = table.Column<int>(type: "integer", nullable: false),
                    Rows = table.Column<int>(type: "integer", nullable: false),
                    Rejected = table.Column<string>(type: "jsonb", nullable: false),
                    StoresNoGeo = table.Column<int>(type: "integer", nullable: false),
                    Error = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ImportRuns", x => x.Day);
                    table.CheckConstraint("CK_ImportRuns_Attempts", "\"Attempts\" BETWEEN 0 AND 3");
                    table.CheckConstraint("CK_ImportRuns_Status", "\"Status\" BETWEEN 0 AND 3");
                });

            migrationBuilder.CreateTable(
                name: "AspNetRoleClaims",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RoleId = table.Column<string>(type: "text", nullable: false),
                    ClaimType = table.Column<string>(type: "text", nullable: true),
                    ClaimValue = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetRoleClaims", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AspNetRoleClaims_AspNetRoles_RoleId",
                        column: x => x.RoleId,
                        principalTable: "AspNetRoles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AspNetUserClaims",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UserId = table.Column<string>(type: "text", nullable: false),
                    ClaimType = table.Column<string>(type: "text", nullable: true),
                    ClaimValue = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetUserClaims", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AspNetUserClaims_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AspNetUserLogins",
                columns: table => new
                {
                    LoginProvider = table.Column<string>(type: "text", nullable: false),
                    ProviderKey = table.Column<string>(type: "text", nullable: false),
                    ProviderDisplayName = table.Column<string>(type: "text", nullable: true),
                    UserId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetUserLogins", x => new { x.LoginProvider, x.ProviderKey });
                    table.ForeignKey(
                        name: "FK_AspNetUserLogins_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AspNetUserRoles",
                columns: table => new
                {
                    UserId = table.Column<string>(type: "text", nullable: false),
                    RoleId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetUserRoles", x => new { x.UserId, x.RoleId });
                    table.ForeignKey(
                        name: "FK_AspNetUserRoles_AspNetRoles_RoleId",
                        column: x => x.RoleId,
                        principalTable: "AspNetRoles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_AspNetUserRoles_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AspNetUserTokens",
                columns: table => new
                {
                    UserId = table.Column<string>(type: "text", nullable: false),
                    LoginProvider = table.Column<string>(type: "text", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    Value = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetUserTokens", x => new { x.UserId, x.LoginProvider, x.Name });
                    table.ForeignKey(
                        name: "FK_AspNetUserTokens_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ShoppingLists",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OwnerId = table.Column<string>(type: "text", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShoppingLists", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ShoppingLists_AspNetUsers_OwnerId",
                        column: x => x.OwnerId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ChainImportDays",
                columns: table => new
                {
                    ChainId = table.Column<int>(type: "integer", nullable: false),
                    Day = table.Column<DateOnly>(type: "date", nullable: false),
                    Rows = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChainImportDays", x => new { x.ChainId, x.Day });
                    table.ForeignKey(
                        name: "FK_ChainImportDays_Chains_ChainId",
                        column: x => x.ChainId,
                        principalTable: "Chains",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ChainProducts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ChainId = table.Column<int>(type: "integer", nullable: false),
                    Code = table.Column<string>(type: "text", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    Category = table.Column<short>(type: "smallint", nullable: false),
                    Gtin = table.Column<string>(type: "char(13)", nullable: true),
                    Brand = table.Column<string>(type: "text", nullable: true),
                    Qty = table.Column<decimal>(type: "numeric", nullable: true),
                    Unit = table.Column<string>(type: "char(2)", nullable: true),
                    CanonicalId = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChainProducts", x => x.Id);
                    table.CheckConstraint("CK_ChainProducts_Category", "\"Category\" BETWEEN 1 AND 101");
                    table.ForeignKey(
                        name: "FK_ChainProducts_CanonicalProducts_CanonicalId",
                        column: x => x.CanonicalId,
                        principalTable: "CanonicalProducts",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ChainProducts_Chains_ChainId",
                        column: x => x.ChainId,
                        principalTable: "Chains",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Stores",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ChainId = table.Column<int>(type: "integer", nullable: false),
                    KzpObjectName = table.Column<string>(type: "text", nullable: false),
                    Address = table.Column<string>(type: "text", nullable: false),
                    Ekatte = table.Column<string>(type: "char(5)", nullable: false),
                    Lat = table.Column<double>(type: "double precision", nullable: true),
                    Lon = table.Column<double>(type: "double precision", nullable: true),
                    GeoStatus = table.Column<short>(type: "smallint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Stores", x => x.Id);
                    table.CheckConstraint("CK_Stores_GeoStatus", "\"GeoStatus\" BETWEEN 0 AND 2");
                    table.ForeignKey(
                        name: "FK_Stores_Chains_ChainId",
                        column: x => x.ChainId,
                        principalTable: "Chains",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ShoppingListMembers",
                columns: table => new
                {
                    ListId = table.Column<int>(type: "integer", nullable: false),
                    UserId = table.Column<string>(type: "text", nullable: false),
                    AddedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShoppingListMembers", x => new { x.ListId, x.UserId });
                    table.ForeignKey(
                        name: "FK_ShoppingListMembers_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ShoppingListMembers_ShoppingLists_ListId",
                        column: x => x.ListId,
                        principalTable: "ShoppingLists",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "MatchReviews",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ProductAId = table.Column<int>(type: "integer", nullable: false),
                    ProductBId = table.Column<int>(type: "integer", nullable: false),
                    Sim = table.Column<decimal>(type: "numeric(4,3)", nullable: false),
                    Status = table.Column<short>(type: "smallint", nullable: false),
                    DecidedBy = table.Column<string>(type: "text", nullable: true),
                    DecidedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MatchReviews", x => x.Id);
                    table.CheckConstraint("CK_MatchReviews_Order", "\"ProductAId\" < \"ProductBId\"");
                    table.CheckConstraint("CK_MatchReviews_Status", "\"Status\" BETWEEN 0 AND 2");
                    table.ForeignKey(
                        name: "FK_MatchReviews_AspNetUsers_DecidedBy",
                        column: x => x.DecidedBy,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_MatchReviews_ChainProducts_ProductAId",
                        column: x => x.ProductAId,
                        principalTable: "ChainProducts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MatchReviews_ChainProducts_ProductBId",
                        column: x => x.ProductBId,
                        principalTable: "ChainProducts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ShoppingListItems",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ListId = table.Column<int>(type: "integer", nullable: false),
                    CanonicalId = table.Column<int>(type: "integer", nullable: true),
                    ChainProductId = table.Column<int>(type: "integer", nullable: true),
                    AnyEquivalent = table.Column<bool>(type: "boolean", nullable: false),
                    Qty = table.Column<decimal>(type: "numeric(8,3)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShoppingListItems", x => x.Id);
                    table.CheckConstraint("CK_ShoppingListItems_AnyEquivalent", "\"AnyEquivalent\" = (\"CanonicalId\" IS NOT NULL)");
                    table.CheckConstraint("CK_ShoppingListItems_OneProduct", "(\"CanonicalId\" IS NULL) <> (\"ChainProductId\" IS NULL)");
                    table.CheckConstraint("CK_ShoppingListItems_Qty", "\"Qty\" > 0");
                    table.ForeignKey(
                        name: "FK_ShoppingListItems_CanonicalProducts_CanonicalId",
                        column: x => x.CanonicalId,
                        principalTable: "CanonicalProducts",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ShoppingListItems_ChainProducts_ChainProductId",
                        column: x => x.ChainProductId,
                        principalTable: "ChainProducts",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ShoppingListItems_ShoppingLists_ListId",
                        column: x => x.ListId,
                        principalTable: "ShoppingLists",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PriceIntervals",
                columns: table => new
                {
                    StoreId = table.Column<int>(type: "integer", nullable: false),
                    ChainProductId = table.Column<int>(type: "integer", nullable: false),
                    FromDay = table.Column<DateOnly>(type: "date", nullable: false),
                    ToDay = table.Column<DateOnly>(type: "date", nullable: true),
                    Retail = table.Column<decimal>(type: "numeric(10,2)", nullable: false),
                    Promo = table.Column<decimal>(type: "numeric(10,2)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PriceIntervals", x => new { x.StoreId, x.ChainProductId, x.FromDay });
                    table.CheckConstraint("CK_PriceIntervals_Days", "\"ToDay\" IS NULL OR \"ToDay\" >= \"FromDay\"");
                    table.CheckConstraint("CK_PriceIntervals_Promo", "\"Promo\" IS NULL OR \"Promo\" > 0");
                    table.CheckConstraint("CK_PriceIntervals_Retail", "\"Retail\" > 0");
                    table.ForeignKey(
                        name: "FK_PriceIntervals_ChainProducts_ChainProductId",
                        column: x => x.ChainProductId,
                        principalTable: "ChainProducts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PriceIntervals_Stores_StoreId",
                        column: x => x.StoreId,
                        principalTable: "Stores",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PromoAssessments",
                columns: table => new
                {
                    StoreId = table.Column<int>(type: "integer", nullable: false),
                    ChainProductId = table.Column<int>(type: "integer", nullable: false),
                    Day = table.Column<DateOnly>(type: "date", nullable: false),
                    Current = table.Column<decimal>(type: "numeric(10,2)", nullable: false),
                    P30 = table.Column<decimal>(type: "numeric(10,2)", nullable: true),
                    Delta = table.Column<decimal>(type: "numeric(6,4)", nullable: true),
                    H = table.Column<bool>(type: "boolean", nullable: false),
                    Class = table.Column<short>(type: "smallint", nullable: false),
                    Z = table.Column<double>(type: "double precision", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PromoAssessments", x => new { x.StoreId, x.ChainProductId, x.Day });
                    table.CheckConstraint("CK_PromoAssessments_Class", "\"Class\" BETWEEN 1 AND 5");
                    table.CheckConstraint("CK_PromoAssessments_Delta", "\"Delta\" IS NULL OR \"Delta\" >= -99.9999");
                    table.ForeignKey(
                        name: "FK_PromoAssessments_ChainProducts_ChainProductId",
                        column: x => x.ChainProductId,
                        principalTable: "ChainProducts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PromoAssessments_Stores_StoreId",
                        column: x => x.StoreId,
                        principalTable: "Stores",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "AppSettings",
                columns: new[] { "Key", "Value" },
                values: new object[] { "FuelPriceEur", "1.30" });

            migrationBuilder.CreateIndex(
                name: "IX_AspNetRoleClaims_RoleId",
                table: "AspNetRoleClaims",
                column: "RoleId");

            migrationBuilder.CreateIndex(
                name: "RoleNameIndex",
                table: "AspNetRoles",
                column: "NormalizedName",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUserClaims_UserId",
                table: "AspNetUserClaims",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUserLogins_UserId",
                table: "AspNetUserLogins",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUserRoles_RoleId",
                table: "AspNetUserRoles",
                column: "RoleId");

            migrationBuilder.CreateIndex(
                name: "EmailIndex",
                table: "AspNetUsers",
                column: "NormalizedEmail");

            migrationBuilder.CreateIndex(
                name: "UserNameIndex",
                table: "AspNetUsers",
                column: "NormalizedUserName",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChainProducts_CanonicalId",
                table: "ChainProducts",
                column: "CanonicalId");

            migrationBuilder.CreateIndex(
                name: "IX_ChainProducts_ChainId_Code",
                table: "ChainProducts",
                columns: new[] { "ChainId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChainProducts_Gtin",
                table: "ChainProducts",
                column: "Gtin");

            migrationBuilder.CreateIndex(
                name: "IX_ChainProducts_Name",
                table: "ChainProducts",
                column: "Name")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "IX_MatchReviews_DecidedBy",
                table: "MatchReviews",
                column: "DecidedBy");

            migrationBuilder.CreateIndex(
                name: "IX_MatchReviews_ProductAId_ProductBId",
                table: "MatchReviews",
                columns: new[] { "ProductAId", "ProductBId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MatchReviews_ProductBId",
                table: "MatchReviews",
                column: "ProductBId");

            migrationBuilder.CreateIndex(
                name: "IX_PriceIntervals_ChainProductId",
                table: "PriceIntervals",
                column: "ChainProductId");

            migrationBuilder.CreateIndex(
                name: "IX_PriceIntervals_StoreId_ChainProductId",
                table: "PriceIntervals",
                columns: new[] { "StoreId", "ChainProductId" },
                filter: "\"ToDay\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PromoAssessments_ChainProductId",
                table: "PromoAssessments",
                column: "ChainProductId");

            migrationBuilder.CreateIndex(
                name: "IX_ShoppingListItems_CanonicalId",
                table: "ShoppingListItems",
                column: "CanonicalId");

            migrationBuilder.CreateIndex(
                name: "IX_ShoppingListItems_ChainProductId",
                table: "ShoppingListItems",
                column: "ChainProductId");

            migrationBuilder.CreateIndex(
                name: "IX_ShoppingListItems_ListId_CanonicalId",
                table: "ShoppingListItems",
                columns: new[] { "ListId", "CanonicalId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ShoppingListItems_ListId_ChainProductId",
                table: "ShoppingListItems",
                columns: new[] { "ListId", "ChainProductId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ShoppingListMembers_UserId",
                table: "ShoppingListMembers",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_ShoppingLists_OwnerId",
                table: "ShoppingLists",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_Stores_ChainId_Ekatte_KzpObjectName",
                table: "Stores",
                columns: new[] { "ChainId", "Ekatte", "KzpObjectName" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Stores_Lat_Lon",
                table: "Stores",
                columns: new[] { "Lat", "Lon" },
                filter: "\"GeoStatus\" = 1");
            migrationBuilder.Sql("""
    CREATE UNIQUE INDEX "IX_Chains_EIK"
    ON "Chains" (
        (split_part("Name", '_',
            array_length(string_to_array("Name", '_'), 1)))
    );
    """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
    DROP INDEX IF EXISTS "IX_Chains_EIK";
    """);
            migrationBuilder.DropTable(
                name: "AppSettings");

            migrationBuilder.DropTable(
                name: "AspNetRoleClaims");

            migrationBuilder.DropTable(
                name: "AspNetUserClaims");

            migrationBuilder.DropTable(
                name: "AspNetUserLogins");

            migrationBuilder.DropTable(
                name: "AspNetUserRoles");

            migrationBuilder.DropTable(
                name: "AspNetUserTokens");

            migrationBuilder.DropTable(
                name: "ChainImportDays");

            migrationBuilder.DropTable(
                name: "GeocodeCache");

            migrationBuilder.DropTable(
                name: "ImportRuns");

            migrationBuilder.DropTable(
                name: "MatchReviews");

            migrationBuilder.DropTable(
                name: "PriceIntervals");

            migrationBuilder.DropTable(
                name: "PromoAssessments");

            migrationBuilder.DropTable(
                name: "ShoppingListItems");

            migrationBuilder.DropTable(
                name: "ShoppingListMembers");

            migrationBuilder.DropTable(
                name: "AspNetRoles");

            migrationBuilder.DropTable(
                name: "Stores");

            migrationBuilder.DropTable(
                name: "ChainProducts");

            migrationBuilder.DropTable(
                name: "ShoppingLists");

            migrationBuilder.DropTable(
                name: "CanonicalProducts");

            migrationBuilder.DropTable(
                name: "Chains");

            migrationBuilder.DropTable(
                name: "AspNetUsers");
        }
    }
}
