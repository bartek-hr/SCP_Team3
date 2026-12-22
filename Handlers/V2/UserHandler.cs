using CargoHUB.Framework;
using CargoHUB.Logics;
using CargoHUB.Models;
using CargoHUB.Models.V2;

namespace CargoHUB.Handlers.V2;

public sealed class UserHandler
{
    private readonly UserLogic _logic;

    public UserHandler(UserLogic logic)
    {
        _logic = logic ?? throw new ArgumentNullException(nameof(logic));
    }

    [Get("/users", version: 2)]
    [Describe("Returns all users with their roles.", Tags = ["Users"], OperationId = "getUsers")]
    public Response<IReadOnlyList<UserResponse>> GetAll() =>
        Response.Ok<IReadOnlyList<UserResponse>>(_logic.GetAll().Select(UserResponse.From).ToList());

    [Get("/users/{id}", version: 2)]
    [Describe("Returns a user with its roles.", Tags = ["Users"], OperationId = "getUser")]
    public Response<UserResponse> GetById(Request request)
    {
        if (!request.TryParam<int>("id", out int id) || id <= 0)
        {
            return Response<UserResponse>.BadRequest();
        }

        User? user = _logic.GetById(id);
        if (user is null)
        {
            return Response<UserResponse>.NotFound();
        }

        return Response.Ok(UserResponse.From(user));
    }

    [Post("/users", version: 2)]
    [Describe("Creates a user with a personal API key.", Tags = ["Users"], OperationId = "createUser",
        SuccessStatus = StatusCodes.Status201Created,
        CanConflict = true,
        Description = "The response holds the personal API key of the user in api_key. It is shown only this once: " +
                      "only its hash is stored. The username is stored lowercase; the same username gives 409.")]
    public Response<CreatedUserResponse> Add(Request<UserRequest> request)
    {
        Response<CreatedUserResponse> response = WriteResponse.Save(() =>
        {
            (User user, string apiKey) = _logic.Add(request.Data.ToUser());
            return CreatedUserResponse.From(user, apiKey);
        }, StatusCodes.Status201Created);

        return response.Body is { } user
            ? response.Header("Location", $"/api/v2/users/{user.Id}")
            : response;
    }

    [Put("/users/{id}", version: 2)]
    [Describe("Replaces a user and all of its roles.", Tags = ["Users"], OperationId = "updateUser",
        CanConflict = true,
        Description = "The API key does not change. Without is_active the user keeps its current state. " +
                      "Returns 409 if the username is already taken.")]
    public Response<UserResponse> Update(Request<UserRequest> request)
    {
        if (!request.TryParam<int>("id", out int id) || id <= 0)
        {
            return Response<UserResponse>.BadRequest();
        }

        return WriteResponse.Save(
            () => _logic.Update(id, request.Data.ToUser(), request.Data.IsActive) is { } user ? UserResponse.From(user) : null,
            StatusCodes.Status200OK);
    }

    [Post("/users/{id}/api-key", version: 2)]
    [Describe("Gives a user a new personal API key.", Tags = ["Users"], OperationId = "rotateUserApiKey",
        Description = "The old key stops working. The new key is shown only this once.")]
    public Response<ApiKeyResponse> RotateApiKey(Request request)
    {
        if (!request.TryParam<int>("id", out int id) || id <= 0)
        {
            return Response<ApiKeyResponse>.BadRequest();
        }

        string? apiKey = _logic.RotateApiKey(id);
        if (apiKey is null)
        {
            return Response<ApiKeyResponse>.NotFound();
        }

        return Response.Ok(new ApiKeyResponse { UserId = id, ApiKey = apiKey });
    }

    [Delete("/users/{id}", version: 2)]
    [Describe("Removes a user with its personal data.", Tags = ["Users"], OperationId = "deleteUser",
        Description = "To block a user without removing it, set is_active to false.")]
    public Response Remove(Request request)
    {
        if (!request.TryParam<int>("id", out int id) || id <= 0)
        {
            return Response.BadRequest();
        }

        if (_logic.GetById(id) is null)
        {
            return Response.NotFound();
        }

        return WriteResponse.Save(() => _logic.Remove(id), StatusCodes.Status200OK);
    }
}
