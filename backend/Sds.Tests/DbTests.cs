namespace Sds.Tests;

public class DbTests
{
    [Fact]
    public void Postgres_url_becomes_npgsql_connection_string()
    {
        Assert.Equal("Host=ep-x.eu-central-1.aws.neon.tech;Port=5432;Database=sds;Username=sds_owner;Password=p@ss:w;SSL Mode=Require",
            Db.ConnectionString("postgresql://sds_owner:p%40ss%3Aw@ep-x.eu-central-1.aws.neon.tech/sds?sslmode=require"));
        Assert.Equal("Host=db;Database=sds", Db.ConnectionString("Host=db;Database=sds"));
    }
}
