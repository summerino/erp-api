using ERP.Common;
using Microsoft.Data.SqlClient;
using System.Data;
using System.Text.RegularExpressions;

namespace ERP.Web.API.Domain.Services;

public class GeneralQuery
{
    public virtual SaveResult DynamicQuery(string connectionString, string query = null, string param1 = null,
        string param2 = null, string param3 = null, string param4 = null, string param5 = null, string source = null)
    {
        var result = new SaveResult(false);

        try
        {
            using var cn = new SqlConnection(connectionString);
            cn.Open();

            var finalQuery = "";
                     
            if (string.IsNullOrWhiteSpace(source))
            {
                var trimmedQuery = Regex.Replace(query, @"\t|\n|\r", " ");
                // Placeholders become parameters instead of string.Format-ing caller values into SQL:
                // '{n}' -> @dqsN, {n} inside another literal -> ' + @dqsN + ', bare {n} -> @dqpN; {{ }} unescape as before.
                finalQuery = Regex.Replace(trimmedQuery, @"\{\{|\}\}|'\{([0-4])\}'|\{([0-4])\}", m =>
                    m.Value == "{{" ? "{" :
                    m.Value == "}}" ? "}" :
                    m.Groups[1].Success ? $"@dqs{m.Groups[1].Value}" :
                    trimmedQuery[..m.Index].Count(c => c == '\'') % 2 == 1 ? $"' + @dqs{m.Groups[2].Value} + '" :
                    $"@dqp{m.Groups[2].Value}");
            }
            else
            {
                // source is spliced in as a table name, so only names configured on a report template are allowed
                using var check = new SqlCommand(
                    "SELECT COUNT(1) FROM General.DynamicReportTemplate WHERE @source IN (SourceParameter1, SourceParameter2, SourceParameter3, SourceParameter4, SourceParameter5)", cn);
                check.Parameters.AddWithValue("@source", source);
                if ((int)check.ExecuteScalar() == 0)
                {
                    result.Message = "Source tidak valid.";
                    return result;
                }

                finalQuery = $"SELECT * FROM {source}";
            }

            using var da = new SqlDataAdapter(finalQuery, cn);
            string[] values = [param1, param2, param3, param4, param5];
            for (var i = 0; i < values.Length; i++)
            {
                // old text for a null param was null: bare -> SQL NULL, quoted -> the string 'null'
                da.SelectCommand.Parameters.AddWithValue($"@dqp{i}", (object)values[i] ?? DBNull.Value);
                da.SelectCommand.Parameters.AddWithValue($"@dqs{i}", values[i] ?? "null");
            }
            var ds = new DataSet();
            da.Fill(ds);

            if (ds.Tables[0].Rows.Count > 0)
            {
                List<dynamic> columns = new();
                for (int i = 0; i < ds.Tables[0].Columns.Count; i++)
                {
                    columns.Add(new
                    {
                        ds.Tables[0].Columns[i].ColumnName,
                        ColumnType = ds.Tables[0].Columns[i].DataType.Name
                    });
                }

                result.Count = ds.Tables[0].Rows.Count;
                result.Data = new
                {
                    result = ds.Tables[0].Rows[0].Table,
                    columns
                };
            }

            result.Success = true;
            result.Message = "Query Succeed.";
        }
        catch (Exception ex)
        {
            result.Message = ex.InnerException?.Message ?? ex.Message;
        }

        return result;
    }
}