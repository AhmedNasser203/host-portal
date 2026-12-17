using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HostPortal.Identity.Data.Migrations
{
    /// <inheritdoc />
    public partial class AccountRoleGrants : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "account_role_grants",
                columns: table => new
                {
                    AccountId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Role = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    GrantedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    GrantedBy = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_account_role_grants", x => new { x.AccountId, x.Role });
                    table.ForeignKey(
                        name: "FK_account_role_grants_portal_accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "portal_accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "account_role_grants");
        }
    }
}
