using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tasker.Storage.Db.Migrations.Postgres
{
    /// <inheritdoc />
    public partial class AddRegistrationClaim : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "registration_claims",
                columns: table => new
                {
                    Name = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_registration_claims", x => x.Name);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "registration_claims");
        }
    }
}
