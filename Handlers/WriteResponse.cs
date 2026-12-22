using CargoHUB.Framework;
using Microsoft.EntityFrameworkCore;

namespace CargoHUB.Handlers;

// The logic layer reports invalid input with ArgumentException (400) and a conflict with
// stored data with InvalidOperationException (409); the message becomes the problem detail.
internal static class WriteResponse
{
    public static Response Save(Action save, int statusCode)
    {
        return Save(() =>
        {
            save();
            return true;
        }, statusCode);
    }

    // For logic methods that return false when the record does not exist.
    public static Response Save(Func<bool> save, int statusCode)
    {
        try
        {
            return save() ? Response.Status(statusCode) : Response.NotFound();
        }
        catch (ArgumentException exception)
        {
            return Response.BadRequest(exception.Message);
        }
        catch (InvalidOperationException exception)
        {
            return Response.Conflict(exception.Message);
        }
        catch (DbUpdateException)
        {
            // Safety net for a unique index or foreign key that a concurrent request got to first.
            return Response.Conflict("The change conflicts with data that is already stored.");
        }
    }

    // For logic methods that return the stored record, or null when it does not exist.
    // The record becomes the response body, e.g. a created record with its new id.
    public static Response<T> Save<T>(Func<T?> save, int statusCode)
        where T : class
    {
        try
        {
            T? body = save();
            return body is null ? Response<T>.NotFound() : Response<T>.Ok(body).WithStatus(statusCode);
        }
        catch (ArgumentException exception)
        {
            return Response<T>.BadRequest(exception.Message);
        }
        catch (InvalidOperationException exception)
        {
            return Response<T>.Conflict(exception.Message);
        }
        catch (DbUpdateException)
        {
            return Response<T>.Conflict("The change conflicts with data that is already stored.");
        }
    }
}
