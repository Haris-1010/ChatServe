using ChatServe.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace ChatServe.Api.Dashboard;

internal static class MenuPhotoEndpoints
{
    private const int MaxBytes = 2 * 1024 * 1024;

    public static void Map(RouteGroupBuilder restaurant)
    {
        var one = restaurant.MapGroup("/menu/{id:int}/photo");
        one.MapGet("", async (int rid, int id, AppDbContext db, HttpResponse response, CancellationToken ct) =>
        {
            var photo = await db.MenuItems.AsNoTracking().Where(m => m.RestaurantId == rid && m.Id == id)
                .Select(m => m.Photo).SingleOrDefaultAsync(ct);
            if (photo is null) return Results.NotFound();
            response.Headers.CacheControl = "private, no-store";
            response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(photo.Data, photo.MimeType);
        });

        one.MapPut("", async (int rid, int id, AppDbContext db, HttpRequest request, CancellationToken ct) =>
        {
            if (request.ContentLength is > MaxBytes)
                return RestaurantEndpoints.Bad("Choose a JPG or PNG photo under 2 MB.");
            var item = await db.MenuItems.Include(m => m.Photo).SingleOrDefaultAsync(m => m.RestaurantId == rid && m.Id == id, ct);
            if (item is null) return Results.NotFound();

            using var contents = new MemoryStream();
            var buffer = new byte[81920];
            int count;
            while ((count = await request.Body.ReadAsync(buffer, ct)) > 0)
            {
                if (contents.Length + count > MaxBytes)
                    return RestaurantEndpoints.Bad("Choose a JPG or PNG photo under 2 MB.");
                contents.Write(buffer, 0, count);
            }

            var bytes = contents.ToArray();
            var mime = ImageType(bytes);
            if (mime is null) return RestaurantEndpoints.Bad("Choose a JPG or PNG photo.");
            if (item.Photo is null)
                db.MenuItemPhotos.Add(new MenuItemPhoto { MenuItemId = id, Data = bytes, MimeType = mime });
            else
            {
                item.Photo.Data = bytes;
                item.Photo.MimeType = mime;
            }
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        one.MapDelete("", async (int rid, int id, AppDbContext db, CancellationToken ct) =>
        {
            var item = await db.MenuItems.Include(m => m.Photo).SingleOrDefaultAsync(m => m.RestaurantId == rid && m.Id == id, ct);
            if (item is null) return Results.NotFound();
            if (item.Photo is not null)
            {
                db.MenuItemPhotos.Remove(item.Photo);
                await db.SaveChangesAsync(ct);
            }
            return Results.NoContent();
        });
    }

    private static string? ImageType(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 33 && bytes.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) && bytes[12..].StartsWith("IHDR"u8))
            return "image/png";
        if (bytes.Length >= 16 && bytes[0] == 255 && bytes[1] == 216 && bytes[2] == 255 && bytes[^2] == 255 && bytes[^1] == 217)
            return "image/jpeg";
        return null;
    }
}
