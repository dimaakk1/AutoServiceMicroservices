using AutoserviceOrders.BLL.DTO;
using AutoserviceOrders.BLL.Services.Interfaces;
using AutoserviceOrders.DAL.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using Grpc.Core;
using VehicleGrpc;
using GrpcStatusCode = Grpc.Core.StatusCode;

namespace AutoserviceOrders.API.Controllers
{
    [Authorize]

    [Route("api/Orders/[controller]")]
    [ApiController]
    public class OrderController : ControllerBase
    {
        private readonly IOrderService _orderService;
        private readonly VehicleRegistry.VehicleRegistryClient _vehicleClient;

        public OrderController(IOrderService orderService, VehicleRegistry.VehicleRegistryClient vehicleClient)
        {
            _orderService = orderService;
            _vehicleClient = vehicleClient;
        }

        [HttpPost]
        public async Task<IActionResult> Create([FromBody] OrderDto orderDto)
        {
            if (orderDto == null)
                return BadRequest();

            var userId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

            if (userId == null)
                return Unauthorized();

            orderDto.UserId = userId; // 🔥 додаємо
            orderDto.OrderDate = DateTime.SpecifyKind(orderDto.OrderDate, DateTimeKind.Utc);
            orderDto.PlannedCompletionAt = null;
            try
            {
                if (orderDto.VehicleId.HasValue)
                {
                    var vehicle = await _vehicleClient.GetOwnedVehicleAsync(new GetOwnedVehicleRequest
                    {
                        VehicleId = orderDto.VehicleId.Value.ToString(),
                        UserId = userId
                    }, deadline: DateTime.UtcNow.AddSeconds(5), cancellationToken: HttpContext.RequestAborted);

                    orderDto.VehicleId = Guid.Parse(vehicle.VehicleId);
                    orderDto.VehicleDisplayName = $"{vehicle.Make} {vehicle.Model} ({vehicle.Year})";
                    orderDto.VehicleVin = vehicle.Vin;
                    orderDto.VehicleLicensePlate = string.IsNullOrWhiteSpace(vehicle.LicensePlate)
                        ? null
                        : vehicle.LicensePlate;
                }
                else
                {
                    orderDto.VehicleDisplayName = null;
                    orderDto.VehicleVin = null;
                    orderDto.VehicleLicensePlate = null;
                }

                var id = await _orderService.CreateOrderAsync(orderDto);

                orderDto.OrderId = id;

                return CreatedAtAction(nameof(GetById), new { id }, orderDto);
            }
            catch (RpcException ex) when (ex.StatusCode is GrpcStatusCode.NotFound or GrpcStatusCode.InvalidArgument)
            {
                return BadRequest(new { message = "Обраний автомобіль не знайдено у вашому гаражі." });
            }
            catch (RpcException ex) when (ex.StatusCode is GrpcStatusCode.Unavailable or GrpcStatusCode.DeadlineExceeded)
            {
                return StatusCode(StatusCodes.Status503ServiceUnavailable, new
                {
                    message = "Не вдалося перевірити автомобіль. Спробуйте ще раз або створіть запис без автомобіля."
                });
            }
            catch (Exception ex)
            {
                return BadRequest(new
                {
                    message = ex.Message
                });
            }

            
        }

        [HttpGet("my")]
        public async Task<IActionResult> GetMyOrders()
        {
            var userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;

            if (userId == null)
                return Unauthorized();

            var orders = await _orderService.GetMyOrdersAsync(userId);

            return Ok(orders);
        }

        [HttpGet("mechanic/my")]
        [Authorize(Roles = "Mechanic")]
        public async Task<IActionResult> GetMechanicOrders()
        {
            var mechanicId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrWhiteSpace(mechanicId))
                return Unauthorized();

            var orders = await _orderService.GetMechanicOrdersAsync(mechanicId);
            return Ok(orders);
        }

        [HttpPut("{id}/assign-mechanic")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> AssignMechanic(int id, [FromBody] AssignMechanicDto dto)
        {
            if (!ModelState.IsValid)
                return ValidationProblem(ModelState);

            var assigned = await _orderService.AssignMechanicAsync(id, dto.MechanicId, dto.MechanicName);
            return assigned
                ? Ok(new { message = "Майстра призначено." })
                : NotFound();
        }

        [HttpPut("{id}/mechanic-status")]
        [Authorize(Roles = "Mechanic")]
        public async Task<IActionResult> UpdateMechanicStatus(int id, [FromBody] UpdateMechanicOrderStatusDto dto)
        {
            var mechanicId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrWhiteSpace(mechanicId))
                return Unauthorized();

            try
            {
                var updated = await _orderService.UpdateMechanicStatusAsync(id, mechanicId, dto.Status);
                return updated
                    ? Ok(new { message = "Статус роботи оновлено." })
                    : NotFound(new { message = "Замовлення не призначене цьому майстру." });
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        [HttpPut("{id:int}/planned-completion")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> SetPlannedCompletion(int id, [FromBody] SetPlannedCompletionDto dto)
        {
            if (dto.PlannedCompletionAt is not { } plannedCompletionAt)
                return BadRequest(new { message = "Вкажіть плановий строк завершення." });

            var result = await _orderService.SetPlannedCompletionAsync(id, plannedCompletionAt);
            return result switch
            {
                PlannedCompletionResult.Saved => NoContent(),
                PlannedCompletionResult.NotFound => NotFound(new { message = "Замовлення не знайдено." }),
                PlannedCompletionResult.BeforeOrAtAppointment => BadRequest(new { message = "Планове завершення має бути пізніше за час запису." }),
                _ => Conflict(new { message = "Плановий строк можна змінювати лише до початку робіт." })
            };
        }

        [HttpPut("{id}/status")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> UpdateStatus(int id, [FromBody] UpdateMechanicOrderStatusDto dto)
        {
            if (!ModelState.IsValid)
                return ValidationProblem(ModelState);

            try
            {
                var updated = await _orderService.UpdateStatusAsync(id, dto.Status);
                return updated
                    ? Ok(new { message = "Статус замовлення оновлено." })
                    : NotFound();
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new { message = ex.Message });
            }
        }

        [HttpPut("{id}/cancel")]
        public async Task<IActionResult> Cancel(int id)
        {
            var userId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

            var order = await _orderService.GetOrderByIdAsync(id);

            if (string.IsNullOrWhiteSpace(userId) || order == null || order.UserId != userId)
                return NotFound();

            if (order.Status is not ("Pending" or "Confirmed"))
                return Conflict(new { message = "Скасувати можна лише замовлення, роботи за яким ще не розпочато." });

            // The loaded DTO may be the cached instance, so do not modify it.
            var cancelled = await _orderService.UpdateOrderAsync(new OrderDto
            {
                OrderId = order.OrderId,
                OrderDate = order.OrderDate,
                Status = "Cancelled"
            });

            return cancelled ? Ok(new { message = "Замовлення скасовано" }) : NotFound();
        }

        [HttpGet("{id}")]
        public async Task<IActionResult> GetById(int id)
        {
            var order = await _orderService.GetOrderByIdAsync(id);
            if (order == null || !order.IsVisibleTo(User))
                return NotFound();

            return Ok(order);
        }

        [HttpGet]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> GetAll()
        {
            var orders = await _orderService.GetAllOrdersAsync();
            return Ok(orders);
        }

        [HttpPut]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> Update([FromBody] OrderDto orderDto)
        {
            if (orderDto == null)
                return BadRequest();

            bool updated = await _orderService.UpdateOrderAsync(orderDto);
            return updated ? NoContent() : NotFound();
        }

        [HttpDelete("{id}")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> Delete(int id)
        {
            bool deleted = await _orderService.DeleteOrderAsync(id);
            return deleted ? NoContent() : NotFound();
        }

        [HttpPost("{id}/confirm")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> Confirm(int id)
        {
            bool confirmed = await _orderService.ConfirmOrderAsync(id);
            return confirmed ? Ok(new { Message = "Order confirmed" }) : NotFound();
        }

        [HttpGet("taken-slots")]
        public async Task<IActionResult> GetTakenSlots(DateTime date)
        {
            var slots = await _orderService.GetTakenSlotsAsync(date);

            return Ok(slots);
        }

        [HttpGet("by-date")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> GetByDate([FromQuery] DateTime date)
        {
            var result = await _orderService.GetOrdersByDateAsync(date);
            return Ok(result);
        }
    }
}
