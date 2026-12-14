using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sds.Api.Dtos;
using Sds.Api.Services;

namespace Sds.Api.Controllers;

[ApiController]
// Dekan: kendi fakültesinin bölümleri ve bölüm başkanı/öğretim elemanı hesapları (servis kapsamı denetler).
[Authorize(Roles = "Admin,Dean")]
[Route("api/admin")]
public class AdminController(AdminService admin) : ControllerBase
{
    // ---------- Fakülte / bölüm ----------

    [HttpGet("faculties")]
    public Task<List<FacultyDto>> Faculties() => admin.FacultiesAsync();

    [Authorize(Roles = "Admin")]
    [HttpPost("faculties")]
    public async Task<List<FacultyDto>> CreateFaculty(SaveFacultyRequest req)
    {
        await admin.SaveFacultyAsync(null, req);
        return await admin.FacultiesAsync();
    }

    [Authorize(Roles = "Admin")]
    [HttpPut("faculties/{id:int}")]
    public async Task<List<FacultyDto>> UpdateFaculty(int id, SaveFacultyRequest req)
    {
        await admin.SaveFacultyAsync(id, req);
        return await admin.FacultiesAsync();
    }

    [Authorize(Roles = "Admin")]
    [HttpDelete("faculties/{id:int}")]
    public async Task<List<FacultyDto>> DeleteFaculty(int id)
    {
        await admin.DeleteFacultyAsync(id);
        return await admin.FacultiesAsync();
    }

    [HttpPost("departments")]
    public async Task<List<FacultyDto>> CreateDepartment(SaveDepartmentRequest req)
    {
        await admin.SaveDepartmentAsync(null, req);
        return await admin.FacultiesAsync();
    }

    [HttpPut("departments/{id:int}")]
    public async Task<List<FacultyDto>> UpdateDepartment(int id, SaveDepartmentRequest req)
    {
        await admin.SaveDepartmentAsync(id, req);
        return await admin.FacultiesAsync();
    }

    [HttpDelete("departments/{id:int}")]
    public async Task<List<FacultyDto>> DeleteDepartment(int id)
    {
        await admin.DeleteDepartmentAsync(id);
        return await admin.FacultiesAsync();
    }

    // ---------- Kullanıcılar ----------

    [HttpGet("users")]
    public Task<List<UserDto>> Users() => admin.UsersAsync();

    [HttpPost("users")]
    public Task<UserDto> CreateUser(CreateUserRequest req) => admin.CreateUserAsync(req);

    [HttpPut("users/{id:int}")]
    public Task<UserDto> UpdateUser(int id, UpdateUserRequest req) => admin.UpdateUserAsync(id, req);

    [HttpDelete("users/{id:int}")]
    public async Task<IActionResult> DeleteUser(int id)
    {
        await admin.DeleteUserAsync(id);
        return NoContent();
    }

    // ---------- Dersler ----------

    [Authorize(Roles = "Admin")]
    [HttpGet("courses")]
    public Task<List<CourseDto>> Courses() => admin.CoursesAsync();
}
