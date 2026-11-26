using System.Security.Claims;
using IronLog.Api.Controllers;
using IronLog.Application.WorkoutSessions;
using IronLog.Domain.Entities;
using IronLog.Persistence;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace IronLog.Tests;

public class WorkoutSessionUpdateTests
{
    [Fact]
    public async Task Update_AddsRemovesAndChangesSetsAndExercisesWithRecalculatedVolume()
    {
        await using var db = Context();
        var owner = Guid.NewGuid();
        var a = new Exercise { UserId = owner, Name = "Squat" };
        var b = new Exercise { UserId = owner, Name = "Hip Thrust" };
        var session = new WorkoutSession { UserId = owner, Title = "Original", BodyWeight = 93,
            WorkoutExercises = [new() { ExerciseId = a.Id, OrderIndex = 1,
                WorkoutSets = [new() { SetNumber = 1, Weight = 50, Reps = 10 }, new() { SetNumber = 2, Weight = 50, Reps = 10 }] },
                new() { ExerciseId = a.Id, OrderIndex = 2, WorkoutSets = [new() { SetNumber = 1, Weight = 10, Reps = 5 }] }] };
        db.AddRange(a, b, session);
        await db.SaveChangesAsync();
        var createdAt = session.CreatedAt;
        var controller = Controller(db, owner);
        var request = Request(b.Id);
        Assert.IsType<NoContentResult>(await controller.Update(session.Id, request));
        db.ChangeTracker.Clear();
        var updated = await db.WorkoutSessions.Include(x => x.WorkoutExercises).ThenInclude(x => x.WorkoutSets).SingleAsync();
        Assert.Equal(session.Id, updated.Id);
        Assert.Equal(createdAt, updated.CreatedAt);
        Assert.Equal("Edited", updated.Title);
        Assert.Equal(600, updated.TotalLoad);
        Assert.Equal(b.Id, Assert.Single(updated.WorkoutExercises).ExerciseId);
        Assert.Single(updated.WorkoutExercises.Single().WorkoutSets);
        request.Exercises.Add(new() { ExerciseId = a.Id, OrderIndex = 2,
            Sets = [new() { SetNumber = 1, Weight = 20, Reps = 5 }, new() { SetNumber = 2, Weight = 25, Reps = 5 }] });
        Assert.IsType<NoContentResult>(await controller.Update(session.Id, request));
        db.ChangeTracker.Clear();
        Assert.Equal(2, await db.WorkoutExercises.CountAsync());
        Assert.Equal(3, await db.WorkoutSets.CountAsync());
        Assert.Equal(825, (await db.WorkoutSessions.SingleAsync()).TotalLoad);
    }

    [Fact]
    public async Task Update_RejectsOtherUsersSessionAndForeignExercisesWithoutChangingData()
    {
        await using var db = Context();
        var owner = Guid.NewGuid();
        var foreign = new Exercise { UserId = Guid.NewGuid(), Name = "Private" };
        var session = new WorkoutSession { UserId = owner, Title = "Original" };
        db.AddRange(session, foreign);
        await db.SaveChangesAsync();
        Assert.IsType<NotFoundResult>(await Controller(db, Guid.NewGuid()).Update(session.Id, Request(foreign.Id)));
        Assert.IsType<BadRequestObjectResult>(await Controller(db, owner).Update(session.Id, Request(foreign.Id)));
        Assert.Equal("Original", session.Title);
        Assert.Empty(db.WorkoutSets);
    }

    [Fact]
    public async Task Update_RejectsInvalidSetsWithoutPartialChanges()
    {
        await using var db = Context();
        var owner = Guid.NewGuid();
        var exercise = new Exercise { UserId = owner, Name = "Squat" };
        var session = new WorkoutSession { UserId = owner, Title = "Original" };
        db.AddRange(exercise, session);
        await db.SaveChangesAsync();
        var request = Request(exercise.Id);
        request.Exercises[0].Sets[0].Reps = 0;
        Assert.IsType<BadRequestObjectResult>(await Controller(db, owner).Update(session.Id, request));
        Assert.Equal("Original", session.Title);
    }

    private static CreateWorkoutSessionRequest Request(Guid exercise) => new() {
        Title = "Edited", SessionDate = new(2026, 11, 26, 0, 0, 0, DateTimeKind.Utc), BodyWeight = 93,
        Exercises = [new() { ExerciseId = exercise, OrderIndex = 1,
            Sets = [new() { SetNumber = 1, Weight = 60, Reps = 10 }] }]
    };
    private static ApplicationDbContext Context() => new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private static WorkoutSessionsController Controller(ApplicationDbContext db, Guid owner) => new(db) {
        ControllerContext = new() { HttpContext = new DefaultHttpContext {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, owner.ToString())], "Test"))
        } }
    };
}
