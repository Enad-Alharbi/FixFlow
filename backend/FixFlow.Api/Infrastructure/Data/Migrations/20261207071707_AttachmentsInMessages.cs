using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FixFlow.Api.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AttachmentsInMessages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "CommentId",
                table: "RequestAttachments",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            // D32: every file now belongs to a message. Each file sent before this becomes its own files-only
            // message from its uploader, at its upload time, reusing the file's id (unique) as the message id.
            migrationBuilder.Sql("""
                INSERT INTO RequestComments (Id, TenantId, RequestId, AuthorId, Body, IsInternal, CreatedAt)
                SELECT Id, TenantId, RequestId, UploadedById, N'', 0, CreatedAt FROM RequestAttachments;
                UPDATE RequestAttachments SET CommentId = Id;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_RequestAttachments_CommentId",
                table: "RequestAttachments",
                column: "CommentId");

            migrationBuilder.AddForeignKey(
                name: "FK_RequestAttachments_RequestComments_CommentId",
                table: "RequestAttachments",
                column: "CommentId",
                principalTable: "RequestComments",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_RequestAttachments_RequestComments_CommentId",
                table: "RequestAttachments");

            migrationBuilder.DropIndex(
                name: "IX_RequestAttachments_CommentId",
                table: "RequestAttachments");

            migrationBuilder.DropColumn(
                name: "CommentId",
                table: "RequestAttachments");
        }
    }
}
