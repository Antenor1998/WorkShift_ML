using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using WorkShiftML.Inference;
using WorkShiftML.Features;
using WorkShiftML.Commands;

namespace WorkShiftML.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class AttendanceController : ControllerBase
    {
        private readonly AttendanceService _service;

        public AttendanceController(AttendanceService service)
        {
            _service = service;
        }


        public class ClassifyRequest
        {
            public string EmployeeId { get; set; } = "";
            public int DynamicScheduleId { get; set; }
            public DateTime CheckUtcTime { get; set; } // llega UTC del biométrico
            public int Offset { get; set; }            // offset minutos/hours que usas (si ya lo tienes)
            public PrevEventContext? Prev { get; set; }
        }



        [HttpPost("train")]
        public async Task<IActionResult> Train()
        {
            try
            {
                await TrainingCommand.GenerateAndTrainAsync();
                return Ok(new { message = "Entrenamiento completado exitosamente" });
            }
            catch (Exception ex)
            {
                return BadRequest(new { error = ex.Message });
            }
        }


        [HttpPost("classify")]
        public async Task<IActionResult> Classify([FromBody] ClassifyRequest req) {
            // Ajusta a local (tu flujo ya lo hace)
            var localTime = req.CheckUtcTime.AddHours(req.Offset);

            var decision = await _service.ClassifyAsync(
                employeeId: req.EmployeeId,
                dynamicScheduleId: req.DynamicScheduleId,
                timestampLocal: localTime,
                prev: req.Prev
            );

            return Ok(decision);
        }
    }
}