using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SiteManagement.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PlansAndCompany : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "BillingOwnerUserId",
                table: "Properties",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "PlanEndsAtUtc",
                table: "Properties",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "TrialEndsAtUtc",
                table: "Properties",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CompanyProfiles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    BrandName = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    LegalName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Domain = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    CompanyWebsite = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    Phone = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    SecondaryPhone = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    WhatsApp = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    Email = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    SupportEmail = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    Address = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    City = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    TaxOffice = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    TaxNumber = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    MersisNumber = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    KepAddress = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    LogoUrl = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    LogoDarkUrl = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    FaviconUrl = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    Instagram = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    LinkedIn = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    X = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    YouTube = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    Facebook = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    WorkingHours = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    UpdatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompanyProfiles", x => x.Id);
                });

            migrationBuilder.InsertData(
                table: "CompanyProfiles",
                columns: new[] { "Id", "Address", "BrandName", "City", "CompanyWebsite", "Domain", "Email", "Facebook", "FaviconUrl", "Instagram", "KepAddress", "LegalName", "LinkedIn", "LogoDarkUrl", "LogoUrl", "MersisNumber", "Phone", "SecondaryPhone", "SupportEmail", "TaxNumber", "TaxOffice", "UpdatedAtUtc", "UpdatedByUserId", "WhatsApp", "WorkingHours", "X", "YouTube" },
                values: new object[] { new Guid("5a7e0000-0000-4000-8000-000000000001"), "Karatepe Mahallesi, Merkez", "OnAl Site Takip", "Yozgat", "https://onalotomasyon.com", "onalsitetakip.com", "info@onalotomasyon.com", null, null, null, null, "OnAl Yazılım Otomasyon Eğitim ve Danışmanlık Ltd. Şti.", null, null, "https://onalotomasyon.com/logo-compact-dark.svg", null, "0505 707 20 05", "0541 876 11 61", "info@onalotomasyon.com", null, null, new DateTimeOffset(new DateTime(2026, 11, 28, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), null, "905057072005", "Hafta içi 09:00–18:00", null, null });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CompanyProfiles");

            migrationBuilder.DropColumn(
                name: "BillingOwnerUserId",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "PlanEndsAtUtc",
                table: "Properties");

            migrationBuilder.DropColumn(
                name: "TrialEndsAtUtc",
                table: "Properties");
        }
    }
}
