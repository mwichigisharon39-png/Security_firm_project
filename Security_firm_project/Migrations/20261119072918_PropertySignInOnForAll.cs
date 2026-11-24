using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Security_firm_project.Migrations
{
    /// <summary>
    /// Every property gets its own sign-in page (/p/{slug}) by default.
    /// Data only (no schema change): switches the sign-in page on for all existing properties and generates a link name
    /// (slug) for any property that has none, unique across all companies (the same rules the app uses: lower-case letters,
    /// digits and single hyphens, 3 to 80 characters, not a reserved word, "-2", "-3" ... added when taken).
    /// New properties are on by default in code (Property.IsLoginEnabled = true) and get their slug on save.
    /// Ops can still switch a property's page off afterwards. Down does nothing: the previous on/off values are not kept.
    /// </summary>
    public partial class PropertySignInOnForAll : Migration
    {
        /// <summary>Runs the SQL as its own dynamic batch (the generated idempotent script would otherwise compile it before the columns exist).</summary>
        private static string Dyn(string sql) => "EXEC(N'" + sql.Replace("'", "''") + "');";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(Dyn("""
                UPDATE [Properties] SET [IsLoginEnabled] = 1 WHERE [IsLoginEnabled] = 0;

                DECLARE @id int, @name nvarchar(max), @src nvarchar(max), @out nvarchar(200), @i int, @ch nchar(1), @prevDash bit, @cand nvarchar(200), @n int, @suffix nvarchar(20);
                DECLARE slugs CURSOR LOCAL FAST_FORWARD FOR
                    SELECT [Id], [Name] FROM [Properties] WHERE [Slug] IS NULL OR LTRIM(RTRIM([Slug])) = N'' ORDER BY [Id];
                OPEN slugs;
                FETCH NEXT FROM slugs INTO @id, @name;
                WHILE @@FETCH_STATUS = 0
                BEGIN
                    SET @src = LOWER(ISNULL(@name, N''));
                    SET @out = N'';
                    SET @i = 1;
                    SET @prevDash = 1;
                    WHILE @i <= LEN(@src) AND LEN(@out) < 80
                    BEGIN
                        SET @ch = SUBSTRING(@src, @i, 1);
                        IF (@ch COLLATE Latin1_General_BIN2 BETWEEN N'a' AND N'z') OR (@ch COLLATE Latin1_General_BIN2 BETWEEN N'0' AND N'9')
                        BEGIN
                            SET @out = @out + @ch;
                            SET @prevDash = 0;
                        END
                        ELSE IF @prevDash = 0
                        BEGIN
                            SET @out = @out + N'-';
                            SET @prevDash = 1;
                        END
                        SET @i = @i + 1;
                    END
                    WHILE LEN(@out) > 0 AND RIGHT(@out, 1) = N'-' SET @out = LEFT(@out, LEN(@out) - 1);

                    IF LEN(@out) < 3 OR @out IN (N'login', N'logout', N'admin', N'ops', N'api', N'new', N'dashboard', N'portal', N'account', N'uploads')
                        SET @out = CASE WHEN LEN(@out) = 0 THEN N'property-' + CAST(@id AS nvarchar(20)) ELSE @out + N'-property' END;

                    SET @cand = @out;
                    SET @n = 1;
                    WHILE EXISTS (SELECT 1 FROM [Properties] WHERE [Slug] = @cand)
                    BEGIN
                        SET @n = @n + 1;
                        SET @suffix = N'-' + CAST(@n AS nvarchar(10));
                        SET @cand = LEFT(@out, 80 - LEN(@suffix)) + @suffix;
                    END
                    UPDATE [Properties] SET [Slug] = @cand WHERE [Id] = @id;
                    FETCH NEXT FROM slugs INTO @id, @name;
                END
                CLOSE slugs;
                DEALLOCATE slugs;
                """));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Data only: nothing to undo (the earlier per-property on/off values and empty slugs are not recorded).
        }
    }
}