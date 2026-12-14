using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Sds.Api.Dtos;
using Sds.Api.Services;

namespace Sds.Api.Controllers;

/// <summary>Sınavın iyileştirme önlemleri (MÜDEK): okuma kapsamdakilere, yazma dersin öğretim elemanına/yardımcılarına açık.</summary>
[ApiController]
[Authorize]
[Route("api/exams/{examId:int}/measures")]
public class MeasuresController(MeasureService measures) : ControllerBase
{
    [HttpGet]
    public Task<List<MeasureDto>> List(int examId) => measures.ListAsync(examId);

    [HttpPost]
    public Task<List<MeasureDto>> Add(int examId, SaveMeasureRequest req) => measures.AddAsync(examId, req);

    [HttpPut("{id:int}")]
    public Task<List<MeasureDto>> Update(int examId, int id, SaveMeasureRequest req) => measures.UpdateAsync(examId, id, req);

    [HttpDelete("{id:int}")]
    public Task<List<MeasureDto>> Delete(int examId, int id) => measures.DeleteAsync(examId, id);
}
