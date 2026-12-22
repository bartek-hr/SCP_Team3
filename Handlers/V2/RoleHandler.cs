using CargoHUB.Framework;
using CargoHUB.Logics;
using CargoHUB.Models;
using CargoHUB.Models.V2;

namespace CargoHUB.Handlers.V2;

public sealed class RoleHandler
{
    private readonly RoleLogic _logic;

    public RoleHandler(RoleLogic logic)
    {
        _logic = logic ?? throw new ArgumentNullException(nameof(logic));
    }

    [Get("/roles", version: 2)]
    [Describe("Returns all roles with their rights.", Tags = ["Roles"], OperationId = "getRoles")]
    public Response<IReadOnlyList<RoleResponse>> GetAll() =>
        Response.Ok<IReadOnlyList<RoleResponse>>(_logic.GetAll().Select(RoleResponse.From).ToList());

    [Get("/roles/{id}", version: 2)]
    [Describe("Returns a role with its rights.", Tags = ["Roles"], OperationId = "getRole")]
    public Response<RoleResponse> GetById(Request request)
    {
        if (!request.TryParam<int>("id", out int id) || id <= 0)
        {
            return Response<RoleResponse>.BadRequest();
        }

        Role? role = _logic.GetById(id);
        if (role is null)
        {
            return Response<RoleResponse>.NotFound();
        }

        return Response.Ok(RoleResponse.From(role));
    }

    [Post("/roles", version: 2)]
    [Describe("Creates a role.", Tags = ["Roles"], OperationId = "createRole", SuccessStatus = StatusCodes.Status201Created,
        CanConflict = true,
        Description = "The name is stored lowercase. A right is a resource of the API (e.g. orders) with get, post, put or delete. " +
                      "A role with the same name gives 409.")]
    public Response<RoleResponse> Add(Request<RoleRequest> request)
    {
        Response<RoleResponse> response = WriteResponse.Save(
            () => RoleResponse.From(_logic.Add(request.Data.ToRole())), StatusCodes.Status201Created);

        return response.Body is { } role
            ? response.Header("Location", $"/api/v2/roles/{role.Id}")
            : response;
    }

    [Put("/roles/{id}", version: 2)]
    [Describe("Replaces a role and all of its rights.", Tags = ["Roles"], OperationId = "updateRole",
        CanConflict = true,
        Description = "A role with the same name gives 409.")]
    public Response<RoleResponse> Update(Request<RoleRequest> request)
    {
        if (!request.TryParam<int>("id", out int id) || id <= 0)
        {
            return Response<RoleResponse>.BadRequest();
        }

        return WriteResponse.Save(
            () => _logic.Update(id, request.Data.ToRole()) is { } role ? RoleResponse.From(role) : null,
            StatusCodes.Status200OK);
    }

    [Delete("/roles/{id}", version: 2)]
    [Describe("Removes a role.", Tags = ["Roles"], OperationId = "deleteRole",
        CanConflict = true,
        Description = "A role that is still assigned to users gives 409.")]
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
