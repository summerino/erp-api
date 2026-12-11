using ERP.Web.API;

// API for the phone app (salesman, warehouse and customer roles). Same services and databases as ERP.Web.API,
// which owns schema migrations and the demo seed.
var builder = WebApplication.CreateBuilder(args);
builder.AddErpCore();

var app = builder.Build();
app.UseErpCore();
app.Run();
