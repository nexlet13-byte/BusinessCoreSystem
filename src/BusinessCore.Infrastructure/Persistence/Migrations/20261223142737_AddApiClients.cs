using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BusinessCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddApiClients : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ApiClients",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false, comment: "連携名（監査項目には api:連携名 と記録される）"),
                    TokenHash = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false, comment: "API トークンの SHA-256（16進）。トークンそのものは保存しない"),
                    TokenPrefix = table.Column<string>(type: "varchar(8)", unicode: false, maxLength: 8, nullable: false, comment: "トークンの先頭部分（一覧での見分け用。認証には使えない）"),
                    ExpiresOn = table.Column<DateOnly>(type: "date", nullable: true, comment: "有効期限（この日の終わりまで。空は期限なし）"),
                    RevokedAt = table.Column<DateTime>(type: "datetime2", nullable: true, comment: "失効した日時（UTC。空は失効していない）"),
                    LastUsedAt = table.Column<DateTime>(type: "datetime2", nullable: true, comment: "最後に使われた日時（UTC。更新は1分に1回まで）"),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApiClients", x => x.Id);
                },
                comment: "連携用アカウント（外部のプログラムが API トークンで本体の API を呼ぶ身元）");

            migrationBuilder.CreateTable(
                name: "ApiClientAccessRules",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ApiClientId = table.Column<int>(type: "int", nullable: false),
                    Feature = table.Column<int>(type: "int", nullable: false, comment: "機能（DepartmentAccessRules と同じ）"),
                    CanView = table.Column<bool>(type: "bit", nullable: false, comment: "照会できる"),
                    CanEdit = table.Column<bool>(type: "bit", nullable: false, comment: "登録・変更できる"),
                    CanCancel = table.Column<bool>(type: "bit", nullable: false, comment: "取消できる"),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApiClientAccessRules", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ApiClientAccessRules_ApiClients_ApiClientId",
                        column: x => x.ApiClientId,
                        principalTable: "ApiClients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                },
                comment: "連携用アカウントの権限（機能ごと）。許可のない機能は行を持たない");

            migrationBuilder.CreateIndex(
                name: "IX_ApiClientAccessRules_ApiClientId_Feature",
                table: "ApiClientAccessRules",
                columns: new[] { "ApiClientId", "Feature" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ApiClients_Name",
                table: "ApiClients",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ApiClients_TokenHash",
                table: "ApiClients",
                column: "TokenHash",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ApiClientAccessRules");

            migrationBuilder.DropTable(
                name: "ApiClients");
        }
    }
}
