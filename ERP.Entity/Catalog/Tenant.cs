using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.Data.SqlClient;

namespace ERP.Entity.Catalog;

[Table("Tenant")]
public class Tenant
{
    public int Id { get; set; }

    [Required]
    [StringLength(20)]
    public string Initial { get; set; }

    [Required]
    [StringLength(50)]
    public string Name { get; set; }

    [Required]
    [StringLength(128)]
    public string ServerName { get; set; }

    [Required]
    [StringLength(128)]
    public string DatabaseName { get; set; }

    [Required]
    [Column(TypeName = "nvarchar")]
    [StringLength(20)]
    public string ServerUserId { get; set; }

    [Required]
    [StringLength(128)]
    public string ServerPassword { get; set; }

    // An empty ServerName means the tenant DB lives on the catalog's server and uses its login,
    // so single-server deployments keep no credentials in the Tenant table.
    public string ConnectionString(string catalogConnection)
    {
        var cs = string.IsNullOrWhiteSpace(ServerName)
            ? new SqlConnectionStringBuilder(catalogConnection)
            : new SqlConnectionStringBuilder
            {
                DataSource = ServerName,
                UserID = ServerUserId,
                Password = ServerPassword,
                MultipleActiveResultSets = true,
                TrustServerCertificate = true,
                ApplicationName = "ERP"
            };
        cs.InitialCatalog = DatabaseName;
        cs.CommandTimeout = 1000;
        return cs.ConnectionString;
    }
}