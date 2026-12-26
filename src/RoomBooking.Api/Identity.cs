namespace RoomBooking;

public static class Identity
{
    private const string Header = "X-User-Id";

    public static string Actor(this HttpContext context) => context.Request.Headers[Header].ToString();

    public static async Task RequireUserAsync(HttpContext context, RequestDelegate next)
    {
        if (context.Request.Headers[Header].Count != 1 || string.IsNullOrWhiteSpace(context.Actor()))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        await next(context);
    }
}
