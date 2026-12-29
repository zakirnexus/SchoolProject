using Elastic.Clients.Elasticsearch;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using SchoolProject.Data;
using SchoolProject.Services;
using SchoolProject.Controllers;
using SchoolProject.Services;
using SchoolProject.Services.Education;
using SchoolProject.Services.Education.Resolvers;

using SchoolProject.Services.Elasticsearch;
using SchoolProject.Services.Elasticsearch.Interfaces;

using SchoolProject.Services.Search;
using SchoolProject.Services.Search.Interfaces;
using SchoolProject.Services.Search.Implementations;

var builder = WebApplication.CreateBuilder(args);

// ===== CONFIGURATION =====
builder.Configuration
    .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
    .AddJsonFile($"appsettings.{builder.Environment.EnvironmentName}.json", optional: true)
    .AddUserSecrets<Program>(optional: true)
    .AddEnvironmentVariables();

// ===== SERVICES =====
builder.Services.AddControllersWithViews();
builder.Services.AddScoped<IListingService, ListingService>();
builder.Services.AddScoped<ISearchService, SearchService>();
builder.Services.AddScoped<ISchoolSearchService, SchoolSearchService>();
builder.Services.AddScoped<ICollegeSearchService, CollegeSearchService>();
builder.Services.AddScoped<ISpecializationSearchService, SpecializationSearchService>();
builder.Services.AddScoped<ICourseSearchService, CourseSearchService>();
builder.Services.AddScoped<SearchIndexBuilder>();
builder.Services.AddScoped<IElasticBulkIndexer, ElasticBulkIndexer>();
builder.Services.AddScoped<IElasticQueryService, ElasticQueryService>();
builder.Services.AddScoped<IElasticSearchService, ElasticSearchService>();
builder.Services.AddScoped<IQueryIntentParser, QueryIntentParser>();
builder.Services.AddScoped<ICourseAliasResolver, CourseAliasResolver>();
builder.Services.AddScoped<ISearchIntentParser, SearchIntentParser>();
builder.Services.AddScoped<IQueryNormalizer, QueryNormalizer>();
builder.Services.AddScoped<ICourseResolver, CourseResolver>();
builder.Services.AddScoped<ICityResolver, CityResolver>();
builder.Services.AddScoped<IListingCourseResolver, ListingCourseResolver>();
builder.Services.AddScoped<IDisplayNameService, DisplayNameService>();
builder.Services.AddSingleton<CollegeListingUrlBuilder>();
builder.Services.AddMemoryCache();
builder.Services.AddHttpClient();
builder.Services.AddHttpContextAccessor();



builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));

builder.Services.AddScoped<NavService>();
builder.Services.AddScoped<SidebarService>();
builder.Services.AddScoped<ContentService>();
builder.Services.AddScoped<EmailService>();
builder.Services.AddScoped<ReCaptchaService>();
builder.Services.AddScoped<SchoolSearchController>();

// Authentication
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Account/Login";
        options.LogoutPath = "/Account/Logout";
        options.AccessDeniedPath = "/Account/AccessDenied";
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = true;
        options.Cookie.HttpOnly = true;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    });

// Authorization
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("AdminOnly", policy => policy.RequireRole("Admin"));
    options.AddPolicy("EditorOrAdmin", policy => policy.RequireRole("Admin", "Editor"));
});

// Elasticsearch 9.x client
var esSettings = new ElasticsearchClientSettings(new Uri("http://localhost:9200"))
    .DefaultIndex("be_search_v1");

builder.Services.AddSingleton(new ElasticsearchClient(esSettings));

// ===== BUILD APP =====
var app = builder.Build();

// ===== MIDDLEWARE PIPELINE =====
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();

// ===== 301 PERMANENT REDIRECTS: OLD COACHING URLS =====
app.Use(async (context, next) =>
{
    var oldPath = context.Request.Path.Value?
        .TrimEnd('/')
        .ToLowerInvariant();

    var newPath = oldPath switch
    {
        "/coaching/sports" =>
            "/sports-coaching-in-bangalore",

        "/coaching/sports/micro-light-flying" =>
            "/aerosports-coaching-in-bangalore",

        "/coaching/swimming" =>
            "/swimming-coaching-in-bangalore",

        "/coaching/tennis" =>
            "/tennis-coaching-in-bangalore",
        
        "/colleges/aviation" =>
            "/aviation-colleges-in-bangalore",

        "/colleges/aviation/pilot-training" =>
            "/pilot-coaching-in-bangalore",

        "/courses/fashion-designing" =>
            "/fashion-design-colleges-in-bangalore",
			
		"/web-design-courses-in-bengaluru" =>
			"/web-design-colleges-in-bangalore",
		
		"/top-big-data-analytics-institutes" =>
			"/data-science-colleges-in-bangalore",

        _ => null
    };

    if (newPath != null)
    {
        // Preserve any query string from the old URL.
        context.Response.Redirect(
            newPath + context.Request.QueryString,
            permanent: true);

        return;
    }

    await next();
});

app.UseStaticFiles();
app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

// ===== SEO ROUTES =====
app.MapControllerRoute(
    name: "tuition-list",
    pattern: "{course}-tutions-in-{city}",
    defaults: new { controller = "College", action = "TuitionList" });

app.MapControllerRoute(
    name: "coaching-list",
    pattern: "{course}-coaching-in-{city}",
    defaults: new
    {
        controller = "College",
        action = "CoachingList"
    });

app.MapControllerRoute(
    name: "college-list",
    pattern: "{course}-colleges-in-{city}",
    defaults: new { controller = "College", action = "List" });

app.MapControllerRoute(
    name: "college-detail",
    pattern: "institute/{slug}",
    defaults: new { controller = "College", action = "Details" });

app.MapControllerRoute(
    name: "school-list",
    pattern: "{board}-schools-in-{city}",
    defaults: new { controller = "School", action = "List" });

app.MapControllerRoute(
    name: "school-detail",
    pattern: "school/{slug}",
    defaults: new { controller = "School", action = "Details" });

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.MapControllerRoute(
    name: "study-abroad",
    pattern: "study-abroad/{countrySlug?}/{instituteSlug?}",
    defaults: new { controller = "StudyAbroad", action = "Index" });

// ===== Reindex code for ElasticSearch =====
// Disabled: this called SchoolSearchController.ReindexAll(), which writes
// school documents (doc IDs "school-{id}") using a different, older
// snake_case schema (doc_type, is_active, city_id, ...) than what
// SearchIndexBuilder/ElasticBulkIndexer now produce (entityType, isActive,
// cityId, ...) for the same index and the same document IDs. Since it ran
// unconditionally on every startup, it was silently overwriting correctly
// indexed school documents with the old, incompatible shape every time the
// app restarted. The correct way to (re)populate the index now is
// POST /admin/search/rebuild-index, which runs SearchIndexBuilder for all
// four entity types (schools, colleges, courses, specializations).
//
// using (var scope = app.Services.CreateScope())
// {
//     var searchController = scope.ServiceProvider.GetRequiredService<SchoolSearchController>();
//     await searchController.ReindexAll();
// }

app.Run();