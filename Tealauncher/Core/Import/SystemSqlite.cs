using System.Runtime.InteropServices;

namespace Tealauncher.Core.Import;

public static class SystemSqlite
{
    const int ReadOnly = 1;
    const int Row = 100;

    [DllImport("winsqlite3")]
    static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out IntPtr db, int flags, IntPtr vfs);

    [DllImport("winsqlite3")]
    static extern int sqlite3_prepare_v2(IntPtr db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, int length, out IntPtr statement, IntPtr tail);

    [DllImport("winsqlite3")]
    static extern int sqlite3_step(IntPtr statement);

    [DllImport("winsqlite3")]
    static extern int sqlite3_column_count(IntPtr statement);

    [DllImport("winsqlite3")]
    static extern IntPtr sqlite3_column_text(IntPtr statement, int column);

    [DllImport("winsqlite3")]
    static extern int sqlite3_finalize(IntPtr statement);

    [DllImport("winsqlite3")]
    static extern int sqlite3_close(IntPtr db);

    public static List<string?[]>? Query(string path, string sql)
    {
        if (!OperatingSystem.IsWindows()) return null;
        var db = IntPtr.Zero;
        var statement = IntPtr.Zero;
        try
        {
            if (sqlite3_open_v2(path, out db, ReadOnly, IntPtr.Zero) != 0) return null;
            if (sqlite3_prepare_v2(db, sql, -1, out statement, IntPtr.Zero) != 0) return null;
            var rows = new List<string?[]>();
            var columns = sqlite3_column_count(statement);
            while (sqlite3_step(statement) == Row)
            {
                var row = new string?[columns];
                for (var i = 0; i < columns; i++) row[i] = Marshal.PtrToStringUTF8(sqlite3_column_text(statement, i));
                rows.Add(row);
            }
            return rows;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
        finally
        {
            if (statement != IntPtr.Zero) sqlite3_finalize(statement);
            if (db != IntPtr.Zero) sqlite3_close(db);
        }
    }
}
