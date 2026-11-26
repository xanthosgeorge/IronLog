using IronLog.Application.WorkoutSessions;
using IronLog.Domain.Entities;
using IronLog.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

namespace IronLog.Api.Controllers;

public record WorkoutSessionPageDto(List<WorkoutSessionDto> Items, int Total, bool HasMore);

[ApiController]
[Authorize]
[Route("api/[controller]")]
public class WorkoutSessionsController : ControllerBase
{
    private readonly ApplicationDbContext _context;

    public WorkoutSessionsController(ApplicationDbContext context)
    {
        _context = context;
    }

    [HttpGet]
    public async Task<ActionResult<List<WorkoutSessionDto>>> GetAll()
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized();

        var sessions = await _context.WorkoutSessions
            .AsNoTracking()
            .Where(x => x.UserId == userId)
            .OrderByDescending(x => x.SessionDate)
            .Select(x => new WorkoutSessionDto
            {
                Id = x.Id,
                Title = x.Title,
                SessionDate = x.SessionDate,
                BodyWeight = x.BodyWeight,
                DurationMinutes = x.DurationMinutes,
                Notes = x.Notes,
                TotalVolume = x.TotalLoad
            })
            .ToListAsync();

        return Ok(sessions);
    }

    [HttpGet("recent")]
    public async Task<IActionResult> GetRecent([FromQuery] int skip = 0)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        if (skip < 0) return BadRequest("Skip cannot be negative.");
        var query = _context.WorkoutSessions.AsNoTracking().Where(x => x.UserId == userId);
        var total = await query.CountAsync();
        var items = await query.OrderByDescending(x => x.SessionDate)
            .ThenByDescending(x => x.CreatedAt).ThenBy(x => x.Id)
            .Skip(skip).Take(10)
            .Select(x => new WorkoutSessionDto
            {
                Id = x.Id, Title = x.Title, SessionDate = x.SessionDate,
                BodyWeight = x.BodyWeight, DurationMinutes = x.DurationMinutes,
                Notes = x.Notes, TotalVolume = x.TotalLoad
            }).ToListAsync();
        return Ok(new WorkoutSessionPageDto(items, total, skip + items.Count < total));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<WorkoutSessionDto>> GetById(Guid id)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized();

        var session = await _context.WorkoutSessions
            .AsNoTracking()
            .Where(x => x.Id == id && x.UserId == userId)
            .Select(x => new WorkoutSessionDto
            {
                Id = x.Id,
                Title = x.Title,
                SessionDate = x.SessionDate,
                BodyWeight = x.BodyWeight,
                DurationMinutes = x.DurationMinutes,
                Notes = x.Notes,
                TotalVolume = x.TotalLoad,
                Exercises = x.WorkoutExercises
                    .OrderBy(e => e.OrderIndex)
                    .Select(e => new WorkoutExerciseDto
                    {
                        Id = e.Id,
                        ExerciseId = e.ExerciseId,
                        ExerciseName = e.Exercise != null ? e.Exercise.Name : string.Empty,
                        OrderIndex = e.OrderIndex,
                        Notes = e.Notes,
                        Sets = e.WorkoutSets
                            .OrderBy(s => s.SetNumber)
                            .Select(s => new WorkoutSetDto
                            {
                                Id = s.Id,
                                SetNumber = s.SetNumber,
                                Weight = s.Weight,
                                Reps = s.Reps.GetValueOrDefault(),
                                ResistanceNote = s.ResistanceNote,
                                Rpe = s.Rpe,
                                IsWarmup = s.IsWarmup
                            })
                            .ToList()
                    })
                    .ToList()
            })
            .FirstOrDefaultAsync();

        if (session is null)
            return NotFound();

        return Ok(session);
    }

    [HttpPost]
    public async Task<ActionResult<WorkoutSessionDto>> Create(CreateWorkoutSessionRequest request)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized();

        var exerciseIds = request.Exercises
            .Select(x => x.ExerciseId)
            .Distinct()
            .ToList();

        var existingExerciseCount = await _context.Exercises
            .CountAsync(x => exerciseIds.Contains(x.Id));

        if (existingExerciseCount != exerciseIds.Count)
            return BadRequest("One or more exercises do not exist.");

        var session = new WorkoutSession
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Title = request.Title.Trim(),
            SessionDate = request.SessionDate,
            BodyWeight = request.BodyWeight,
            DurationMinutes = request.DurationMinutes,
            Notes = request.Notes?.Trim(),
            TotalLoad = CalculateTotalLoad(request),
            WorkoutExercises = request.Exercises.Select(exercise => new WorkoutExercise
            {
                Id = Guid.NewGuid(),
                ExerciseId = exercise.ExerciseId,
                OrderIndex = exercise.OrderIndex,
                Notes = exercise.Notes?.Trim(),
                WorkoutSets = exercise.Sets.Select(set => new WorkoutSet
                {
                    Id = Guid.NewGuid(),
                    SetNumber = set.SetNumber,
                    Weight = set.Weight,
                    Reps = set.Reps,
                    ResistanceNote = set.ResistanceNote?.Trim(),
                    Rpe = set.Rpe,
                    IsWarmup = set.IsWarmup
                }).ToList()
            }).ToList()
        };

        _context.WorkoutSessions.Add(session);
        await _context.SaveChangesAsync();

        return CreatedAtAction(nameof(GetById), new { id = session.Id }, new { session.Id });
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, CreateWorkoutSessionRequest request)
    {
        if (!TryGetUserId(out var userId)) return Unauthorized();
        var session = await _context.WorkoutSessions.Include(x => x.WorkoutExercises)
            .ThenInclude(x => x.WorkoutSets).FirstOrDefaultAsync(x => x.Id == id && x.UserId == userId);
        if (session is null) return NotFound();
        if (string.IsNullOrWhiteSpace(request.Title) || request.Title.Trim().Length > 200 ||
            request.SessionDate == default || request.SessionDate.Kind != DateTimeKind.Utc ||
            request.DurationMinutes < 0 || request.Notes?.Length > 2000 ||
            request.Exercises is null || request.Exercises.Count == 0 ||
            request.Exercises.Any(x => x is null || x.OrderIndex <= 0 || x.Sets is null || x.Sets.Count == 0 ||
                x.Notes?.Length > 2000 || x.Sets.Any(s => s is null || s.SetNumber <= 0 || s.Reps <= 0 ||
                    s.Weight < 0 || s.Rpe < 1 || s.Rpe > 10 || s.ResistanceNote?.Length > 1000) ||
                x.Sets.Select(s => s.SetNumber).Distinct().Count() != x.Sets.Count) ||
            request.Exercises.Select(x => x.OrderIndex).Distinct().Count() != request.Exercises.Count)
            return BadRequest("Provide valid workout details, exercises and sets.");

        var exerciseIds = request.Exercises.Select(x => x.ExerciseId).Distinct().ToList();
        if (await _context.Exercises.CountAsync(x => x.UserId == userId && exerciseIds.Contains(x.Id)) != exerciseIds.Count)
            return BadRequest("One or more exercises do not belong to your exercise library.");

        session.Title = request.Title.Trim();
        session.SessionDate = request.SessionDate;
        session.BodyWeight = request.BodyWeight;
        session.DurationMinutes = request.DurationMinutes;
        session.Notes = request.Notes?.Trim();
        session.TotalLoad = CalculateTotalLoad(request);
        var orders = request.Exercises.Select(x => x.OrderIndex).ToHashSet();
        _context.WorkoutExercises.RemoveRange(session.WorkoutExercises.Where(x => !orders.Contains(x.OrderIndex)));
        foreach (var exercise in request.Exercises)
        {
            var row = session.WorkoutExercises.FirstOrDefault(x => x.OrderIndex == exercise.OrderIndex);
            if (row is null)
            {
                row = new WorkoutExercise { OrderIndex = exercise.OrderIndex };
                session.WorkoutExercises.Add(row);
                _context.WorkoutExercises.Add(row);
            }
            row.ExerciseId = exercise.ExerciseId;
            row.Notes = exercise.Notes?.Trim();
            var numbers = exercise.Sets.Select(x => x.SetNumber).ToHashSet();
            _context.WorkoutSets.RemoveRange(row.WorkoutSets.Where(x => !numbers.Contains(x.SetNumber)));
            foreach (var set in exercise.Sets)
            {
                var stored = row.WorkoutSets.FirstOrDefault(x => x.SetNumber == set.SetNumber);
                if (stored is null)
                {
                    stored = new WorkoutSet { SetNumber = set.SetNumber };
                    row.WorkoutSets.Add(stored);
                    _context.WorkoutSets.Add(stored);
                }
                stored.Weight = set.Weight;
                stored.Reps = set.Reps;
                stored.ResistanceNote = set.ResistanceNote?.Trim();
                stored.Rpe = set.Rpe;
                stored.IsWarmup = set.IsWarmup;
            }
        }
        // One SaveChanges transaction keeps session, exercises, sets and volume consistent.
        await _context.SaveChangesAsync();
        return NoContent();
    }

    private static decimal CalculateTotalLoad(CreateWorkoutSessionRequest request)
    {
        return request.Exercises
            .SelectMany(exercise => exercise.Sets)
            .Sum(set => (set.Weight ?? 0) * set.Reps);
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized();

        var session = await _context.WorkoutSessions
            .Include(x => x.WorkoutExercises)
            .ThenInclude(x => x.WorkoutSets)
            .FirstOrDefaultAsync(x => x.Id == id && x.UserId == userId);

        if (session is null)
            return NotFound();

        _context.WorkoutSessions.Remove(session);
        await _context.SaveChangesAsync();

        return NoContent();
    }

    private bool TryGetUserId(out Guid userId)
    {
        var claim = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        return Guid.TryParse(claim, out userId);
    }
}
