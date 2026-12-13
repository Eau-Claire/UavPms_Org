using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NetTopologySuite.Geometries;
using UavPms.OperationsService.Application.Common.Exceptions;
using UavPms.OperationsService.Application.Common.Options;
using UavPms.OperationsService.Application.Features.Assessments.DTOs;
using UavPms.OperationsService.Application.Features.FlightControllers.DTOs;
using UavPms.OperationsService.Application.Features.Gis.Infrastructure;
using UavPms.OperationsService.Application.Features.Maintenance.DTOs;
using UavPms.OperationsService.Application.Features.Missions.DTOs;
using UavPms.OperationsService.Application.Features.Reports.Commands.ApproveReport;
using UavPms.OperationsService.Application.Features.Reports.Commands.CreateReport;
using UavPms.OperationsService.Application.Features.Reports.Commands.SubmitReport;
using UavPms.OperationsService.Domain.Entities;
using UavPms.OperationsService.Domain.Enums;
using UavPms.OperationsService.Domain.Interfaces.Services;
using UavPms.OperationsService.Infrastructure.Authorization;
using UavPms.OperationsService.Infrastructure.Persistence;
using UavPms.OperationsService.Infrastructure.Repositories;
using UavPms.OperationsService.Infrastructure.Services;
using UavPms.Shared.Contracts.Constants;

namespace UavPms.OperationsService.IntegrationTests;

/// <summary>
/// Bottom-Up Modular Integration Tests:
/// Combines small, focused pairs/triads of modules step-by-step from foundation (Level 1) up to cross-module
/// workflows (Level 4), verifying exact State Machine transitions, SystemSettings rules, and DB persistence.
/// Runs against real PostgreSQL/PostGIS when Docker is available (e.g. CI), and falls back to a shared InMemory
/// store when Docker is unavailable locally so the integration logic is always executed.
/// </summary>
[Collection(PostgresCollection.Name)]
public class BottomUpModularIntegrationTests
{
    private readonly PostgresFixture _pg;

    public BottomUpModularIntegrationTests(PostgresFixture pg) => _pg = pg;

    private sealed class TestDatabaseScope : IAsyncDisposable
    {
        private readonly PostgresFixture _pg;
        private readonly string _inMemoryDbName = $"bottom-up-it-{Guid.NewGuid():N}";

        public bool IsPostgres => _pg.Available;

        public TestDatabaseScope(PostgresFixture pg) => _pg = pg;

        public ApplicationDbContext CreateContext(ICurrentUserServices? user = null)
        {
            if (_pg.Available)
            {
                return _pg.CreateContext(user);
            }

            var options = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase(_inMemoryDbName)
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;
            return new ApplicationDbContext(options, user ?? Mock.Of<ICurrentUserServices>());
        }

        public async Task<Guid> SeedUserAsync(string tag, string role, Guid? regionId = null)
        {
            await using var db = CreateContext();
            Guid userId;
            if (_pg.Available)
            {
                userId = await Mf01Seed.InsertUserAsync(db, tag, role);
            }
            else
            {
                userId = Guid.NewGuid();
                var roleEntity = await db.Roles.FirstOrDefaultAsync(r => r.RoleName == role);
                if (roleEntity == null)
                {
                    roleEntity = new Role { Id = db.Roles.Local.Count + 10 + Math.Abs(role.GetHashCode() % 1000), RoleName = role, Description = role };
                    db.Roles.Add(roleEntity);
                }

                var user = new User
                {
                    Id = userId,
                    FullName = $"{role} {tag}",
                    Email = $"{role.ToLowerInvariant()}-{userId:N}@{tag}.it.test",
                    Phone = string.Empty,
                    Status = "Active",
                    IsEmailVerified = true
                };
                db.Users.Add(user);
                db.UserRoles.Add(new UserRole { UserId = userId, RoleId = roleEntity.Id, Role = roleEntity, User = user });
                await db.SaveChangesAsync();
            }

            if (regionId.HasValue)
            {
                db.UserGeographicScopes.Add(new UserGeographicScope { UserId = userId, RegionId = regionId.Value });
                await db.SaveChangesAsync();
            }

            return userId;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static ICurrentUserServices UserContext(Guid userId, string role)
    {
        var mock = new Mock<ICurrentUserServices>();
        mock.SetupGet(u => u.UserId).Returns(userId);
        mock.SetupGet(u => u.IsAuthenticated).Returns(true);
        mock.SetupGet(u => u.Roles).Returns(new[] { role });
        mock.SetupGet(u => u.Username).Returns(role);
        return mock.Object;
    }

    // =========================================================================================================
    // LEVEL 1 (MF01): SystemSettingService + DroneTechnicalInspectionService + PreMissionAssessmentService
    // =========================================================================================================
    [Fact]
    public async Task Level1_Mf01_TechnicalInspectionAndSystemSettings_ShouldUnlockAssessmentReadiness()
    {
        await using var scope = new TestDatabaseScope(_pg);
        var tag = Mf01Seed.Tag();

        Guid regionId, lineId, tower1Id, tower2Id, droneId;
        await using (var db = scope.CreateContext())
        {
            var parent = new Region { Id = Guid.NewGuid(), Code = $"P-{tag}", Name = $"Province {tag}", Type = RegionTypes.Province };
            var region = new Region { Id = Guid.NewGuid(), Code = $"R-{tag}", Name = $"Region {tag}", Type = RegionTypes.Ward, ParentId = parent.Id };
            // BE-REQ-226: cột seed nằm liền nhau trên 1 tuyến của dự án.
            var line = new TransmissionLine { Id = Guid.NewGuid(), RegionId = region.Id, LineCode = $"LN-{tag}-1", Name = $"Line {tag} L1" };
            var t1 = new Tower { Id = Guid.NewGuid(), RegionId = region.Id, TransmissionLineId = line.Id, SequenceOrder = 1, TowerCode = $"T-{tag}-1", Geom = new Point(105.85, 21.03) { SRID = 4326 } };
            var t2 = new Tower { Id = Guid.NewGuid(), RegionId = region.Id, TransmissionLineId = line.Id, SequenceOrder = 2, TowerCode = $"T-{tag}-2", Geom = new Point(105.851, 21.031) { SRID = 4326 } };
            var drone = new Uav
            {
                Id = Guid.NewGuid(),
                UavCode = $"UAV-{tag}",
                Name = "M300",
                Model = "DJI M300",
                SerialNumber = $"SN-{tag}",
                AssignedRegionId = region.Id,
                OperationalStatus = DroneOperationalStatus.Available,
                TechnicalHealth = TechnicalHealth.Unknown, // Not yet inspected!
                FlightEnduranceMinutes = 45,
                OperationalRangeKm = 12,
                BatteryLevel = 92
            };
            regionId = region.Id;
            lineId = line.Id;
            tower1Id = t1.Id;
            tower2Id = t2.Id;
            droneId = drone.Id;

            db.AddRange(parent, region, line, t1, t2, drone);
            await db.SaveChangesAsync();
        }

        var managerId = await scope.SeedUserAsync(tag, UserRoles.Manager, regionId);
        await scope.SeedUserAsync(tag, UserRoles.Inspector, regionId);
        await scope.SeedUserAsync(tag, UserRoles.Analyst, regionId);
        var technicianId = await scope.SeedUserAsync(tag, UserRoles.Technician, regionId);

        // 1. Configure SystemSettings: Assessment:ValidityHours = 168 (7 days) & Drone:InspectionValidityDays = 45
        // We schedule the assessment 30 days in the future so any 7-day drone inspections created by earlier tests in the
        // shared PostGIS container are already expired at plannedStart, isolating this test's UAV completely.
        await using (var db = scope.CreateContext(UserContext(managerId, UserRoles.Manager)))
        {
            // #200: PUT chỉ sửa khóa đã có; khóa MF01 do seeder tạo lúc app khởi động nên chạy seeder như prod.
            await SystemSettingDefaultsSeeder.AddMissingAsync(db, default);
            // Khóa Drone do migration SQL tạo; chạy InMemory (không có PostgreSQL) thì thêm dòng như DB đã migrate.
            if (!scope.IsPostgres && !await db.SystemSettings.AnyAsync(x => x.Key == SettingKeys.DroneInspectionValidityDays))
            {
                db.SystemSettings.Add(new SystemSetting { Key = SettingKeys.DroneInspectionValidityDays, Value = "7", Category = "Drone", DataType = "Int" });
                await db.SaveChangesAsync();
            }
            var settingService = new SystemSettingService(db, NullLogger<SystemSettingService>.Instance);
            await settingService.UpdateAsync(SettingKeys.AssessmentValidityHours, "168");
            await settingService.UpdateAsync(SettingKeys.DroneInspectionValidityDays, "45");
        }

        // 2. Manager creates PreMissionAssessment before drone is inspected -> Status must be NotReady
        var plannedStart = DateTime.UtcNow.AddDays(30);
        var plannedEnd = plannedStart.AddHours(4);
        Guid assessmentId;
        await using (var db = scope.CreateContext(UserContext(managerId, UserRoles.Manager)))
        {
            var project = new InspectionProject
            {
                Id = Guid.NewGuid(),
                ProjectCode = $"PRJ-{tag}-L1",
                Name = $"Project {tag} L1",
                RegionId = regionId,
                ManagerId = managerId,
                Status = InspectionProjectStatus.Active,
                StartDate = DateTime.UtcNow.AddDays(-1),
                EndDate = plannedEnd.AddDays(5),
                Lines = { new InspectionProjectLine { TransmissionLineId = lineId } }
            };
            db.InspectionProjects.Add(project);
            await db.SaveChangesAsync();

            var assessmentService = new PreMissionAssessmentService(db, UserContext(managerId, UserRoles.Manager));
            var assessment = await assessmentService.CreateAsync(
                regionId, plannedStart, plannedEnd, new[] { tower1Id, tower2Id }, null, null, CancellationToken.None, projectId: project.Id);

            assessmentId = assessment.Id;
            assessment.Status.Should().Be(PreMissionAssessmentStatus.NotReady);
            assessment.ValidUntil.Should().BeCloseTo(DateTime.UtcNow.AddHours(168), TimeSpan.FromMinutes(2));
        }

        // 3. Technician submits passing BIST technical inspection -> UAV health becomes Healthy (valid for 45 days > 30 days)
        await using (var db = scope.CreateContext(UserContext(technicianId, UserRoles.Technician)))
        {
            var settingService = new SystemSettingService(db, NullLogger<SystemSettingService>.Instance);
            var inspectionService = new DroneTechnicalInspectionService(
                db, UserContext(technicianId, UserRoles.Technician), settingService);

            var inspection = await inspectionService.SubmitInspectionAsync(new DroneInspectionSubmitRequest(
                droneId,
                "BIST pre-flight check passed",
                new List<DroneMetricSubmitDto>
                {
                    new("BATTERY_HEALTH", "Power", 92m, Passed: true, Critical: true, Severity: "High"),
                    new("RF_LINK_QUALITY", "Comms", 88m, Passed: true, Critical: true, Severity: "High")
                }), CancellationToken.None);

            inspection.Status.Should().Be(DroneTechnicalInspectionStatus.Passed);
            inspection.Health.Should().Be(TechnicalHealth.Healthy);
            inspection.ValidUntil.Should().BeCloseTo(DateTime.UtcNow.AddDays(45), TimeSpan.FromMinutes(2));
            await settingService.UpdateAsync(SettingKeys.DroneInspectionValidityDays, "7");
        }

        // 4. Manager re-evaluates PreMissionAssessment -> Status transitions NotReady -> Ready
        await using (var db = scope.CreateContext(UserContext(managerId, UserRoles.Manager)))
        {
            var assessmentService = new PreMissionAssessmentService(db, UserContext(managerId, UserRoles.Manager));
            var evaluated = await assessmentService.EvaluateAsync(assessmentId, CancellationToken.None);

            evaluated.Status.Should().Be(PreMissionAssessmentStatus.Ready);
            evaluated.OverallTechnicalHealth.Should().Be(TechnicalHealth.Healthy);
            evaluated.DroneCandidates.Should().Contain(d => d.DroneId == droneId && d.IsEligible);
        }
    }

    // =========================================================================================================
    // LEVEL 2 (MF01 -> MF02): PreMissionAssessmentService + MissionLifecycleService + ResourceBookings
    // =========================================================================================================
    [Fact]
    public async Task Level2_Mf01ToMf02_CreateMissionFromAssessment_AndMemberAcceptance_ShouldTransitionToConfirmed()
    {
        await using var scope = new TestDatabaseScope(_pg);
        var tag = Mf01Seed.Tag();

        Guid regionId, lineId, towerId, droneId;
        await using (var db = scope.CreateContext())
        {
            var parent = new Region { Id = Guid.NewGuid(), Code = $"P-{tag}", Name = $"Province {tag}", Type = RegionTypes.Province };
            var region = new Region { Id = Guid.NewGuid(), Code = $"R-{tag}", Name = $"Region {tag}", Type = RegionTypes.Ward, ParentId = parent.Id };
            // BE-REQ-226: cột seed thuộc tuyến của dự án.
            var line = new TransmissionLine { Id = Guid.NewGuid(), RegionId = region.Id, LineCode = $"LN-{tag}-2", Name = $"Line {tag} L2" };
            var tower = new Tower { Id = Guid.NewGuid(), RegionId = region.Id, TransmissionLineId = line.Id, SequenceOrder = 1, TowerCode = $"T-{tag}-1", Geom = new Point(105.85, 21.03) { SRID = 4326 } };
            var drone = new Uav
            {
                Id = Guid.NewGuid(),
                UavCode = $"UAV-{tag}",
                Name = "M300",
                Model = "DJI M300",
                SerialNumber = $"SN-{tag}",
                AssignedRegionId = region.Id,
                OperationalStatus = DroneOperationalStatus.Available,
                TechnicalHealth = TechnicalHealth.Healthy,
                FlightEnduranceMinutes = 45,
                OperationalRangeKm = 12,
                BatteryLevel = 95
            };
            regionId = region.Id;
            lineId = line.Id;
            towerId = tower.Id;
            droneId = drone.Id;

            db.AddRange(parent, region, line, tower, drone);
            db.DroneTechnicalInspections.Add(new DroneTechnicalInspection
            {
                Id = Guid.NewGuid(),
                DroneId = drone.Id,
                Status = DroneTechnicalInspectionStatus.Passed,
                Health = TechnicalHealth.Healthy,
                StartedAt = DateTime.UtcNow.AddHours(-1),
                CompletedAt = DateTime.UtcNow.AddHours(-1),
                ValidUntil = DateTime.UtcNow.AddDays(7),
                PolicyVersion = "v2.0"
            });
            await db.SaveChangesAsync();
        }

        var managerId = await scope.SeedUserAsync(tag, UserRoles.Manager, regionId);
        var inspectorId = await scope.SeedUserAsync(tag, UserRoles.Inspector, regionId);
        var analystId = await scope.SeedUserAsync(tag, UserRoles.Analyst, regionId);
        var technicianId = await scope.SeedUserAsync(tag, UserRoles.Technician, regionId);

        // 1. Create Ready Assessment
        var plannedStart = DateTime.UtcNow.AddHours(1);
        var plannedEnd = plannedStart.AddHours(3);
        Guid assessmentId;
        await using (var db = scope.CreateContext(UserContext(managerId, UserRoles.Manager)))
        {
            var project = new InspectionProject
            {
                Id = Guid.NewGuid(),
                ProjectCode = $"PRJ-{tag}-L2",
                Name = $"Project {tag} L2",
                RegionId = regionId,
                ManagerId = managerId,
                Status = InspectionProjectStatus.Active,
                StartDate = DateTime.UtcNow.AddDays(-1),
                EndDate = plannedEnd.AddDays(5),
                Lines = { new InspectionProjectLine { TransmissionLineId = lineId } }
            };
            db.InspectionProjects.Add(project);
            await db.SaveChangesAsync();

            var assessmentService = new PreMissionAssessmentService(db, UserContext(managerId, UserRoles.Manager));
            var assessment = await assessmentService.CreateAsync(
                regionId, plannedStart, plannedEnd, new[] { towerId }, null, null, CancellationToken.None, projectId: project.Id);
            assessment.Status.Should().Be(PreMissionAssessmentStatus.Ready);
            assessmentId = assessment.Id;
        }

        // 2. Create the Draft, then Dispatch to consume the Assessment and book resources.
        Guid missionId;
        await using (var db = scope.CreateContext(UserContext(managerId, UserRoles.Manager)))
        {
            var assessmentService = new PreMissionAssessmentService(db, UserContext(managerId, UserRoles.Manager));
            var mission = await assessmentService.CreateMissionFromAssessmentAsync(
                new CreateMissionFromAssessmentRequest(
                    assessmentId,
                    $"Mission {tag}",
                    "Modular integration test mission",
                    new List<MissionPersonnelAssignmentRequest>
                    {
                        new(inspectorId, "INSPECTOR", true),
                        new(analystId, "ANALYST", true),
                        new(technicianId, "TECHNICIAN", true)
                    },
                    new List<Guid> { droneId }),
                CancellationToken.None);

            missionId = mission.Id;
            mission.Status.Should().Be(MissionStatus.Draft);
        }

        await using (var db = scope.CreateContext(UserContext(managerId, UserRoles.Manager)))
        {
            var assessmentService = new PreMissionAssessmentService(db, UserContext(managerId, UserRoles.Manager));
            var dispatched = await assessmentService.DispatchDraftMissionAsync(missionId, null, CancellationToken.None);
            dispatched.Status.Should().Be(MissionStatus.PendingAcceptance);
        }

        await using (var db = scope.CreateContext())
        {
            var storedAssessment = await db.PreMissionAssessments.SingleAsync(a => a.Id == assessmentId);
            storedAssessment.Status.Should().Be(PreMissionAssessmentStatus.Completed);

            var activeBookings = await db.ResourceBookings
                .Where(b => b.MissionId == missionId && b.Status == ResourceBookingStatus.Active)
                .ToListAsync();
            activeBookings.Should().HaveCount(4); // Inspector, Analyst, Technician, Drone (BR-039)
        }

        // 3. Inspector and Technician accept -> still PendingAcceptance because Analyst is also required
        await using (var db = scope.CreateContext(UserContext(inspectorId, UserRoles.Inspector)))
        {
            var lifecycle = new MissionLifecycleService(db, UserContext(inspectorId, UserRoles.Inspector));
            await lifecycle.AcceptAssignmentAsync(missionId, CancellationToken.None);
        }
        await using (var db = scope.CreateContext(UserContext(technicianId, UserRoles.Technician)))
        {
            var lifecycle = new MissionLifecycleService(db, UserContext(technicianId, UserRoles.Technician));
            await lifecycle.AcceptAssignmentAsync(missionId, CancellationToken.None);
        }

        await using (var db = scope.CreateContext())
        {
            (await db.Missions.SingleAsync(m => m.Id == missionId)).Status.Should().Be(MissionStatus.PendingAcceptance);
        }

        // 4. Analyst accepts -> all required members accepted -> Mission transitions PendingAcceptance -> Confirmed
        await using (var db = scope.CreateContext(UserContext(analystId, UserRoles.Analyst)))
        {
            var lifecycle = new MissionLifecycleService(db, UserContext(analystId, UserRoles.Analyst));
            await lifecycle.AcceptAssignmentAsync(missionId, CancellationToken.None);
        }

        await using (var db = scope.CreateContext())
        {
            var confirmedMission = await db.Missions.SingleAsync(m => m.Id == missionId);
            confirmedMission.Status.Should().Be(MissionStatus.Confirmed);
            confirmedMission.AcceptedAt.Should().NotBeNull();
        }
    }

    // =========================================================================================================
    // LEVEL 3 (MF03): Check-in, flight log submission and mission completion
    // =========================================================================================================
    [Fact]
    public async Task Level3_Mf03_GeofenceCheckIn_Start_SubmitFlightLog_AndComplete_ShouldPreserveLogAndReleaseResources()
    {
        await using var scope = new TestDatabaseScope(_pg);
        var tag = Mf01Seed.Tag();

        Guid regionId, towerId, droneId, missionId;
        var droneCode = $"UAV-{tag}";
        await using (var db = scope.CreateContext())
        {
            var parent = new Region { Id = Guid.NewGuid(), Code = $"P-{tag}", Name = $"Province {tag}", Type = RegionTypes.Province };
            var region = new Region { Id = Guid.NewGuid(), Code = $"R-{tag}", Name = $"Region {tag}", Type = RegionTypes.Ward, ParentId = parent.Id };
            var tower = new Tower
            {
                Id = Guid.NewGuid(),
                RegionId = region.Id,
                TowerCode = $"T-{tag}-1",
                Geom = new Point(106.7055, 10.7770) { SRID = 4326 }
            };
            var drone = new Uav
            {
                Id = Guid.NewGuid(),
                UavCode = droneCode,
                Name = "M300",
                Model = "DJI M300",
                SerialNumber = $"SN-{tag}",
                AssignedRegionId = region.Id,
                OperationalStatus = DroneOperationalStatus.Available,
                TechnicalHealth = TechnicalHealth.Healthy,
                FlightStatus = DroneStatus.Idle,
                BatteryLevel = 100
            };
            regionId = region.Id;
            towerId = tower.Id;
            droneId = drone.Id;
            db.AddRange(parent, region, tower, drone);
            await db.SaveChangesAsync();
        }

        var managerId = await scope.SeedUserAsync(tag, UserRoles.Manager, regionId);
        var inspectorId = await scope.SeedUserAsync(tag, UserRoles.Inspector, regionId);

        await using (var db = scope.CreateContext())
        {
            var mission = new Mission
            {
                Id = Guid.NewGuid(),
                MissionCode = $"MS-{tag}",
                Title = $"Flight {tag}",
                ManagerId = managerId,
                RegionId = regionId,
                UavId = droneId,
                Status = MissionStatus.Confirmed,
                PlannedStart = DateTime.UtcNow.AddMinutes(10),
                PlannedEnd = DateTime.UtcNow.AddHours(2)
            };
            mission.MissionTargets.Add(new MissionTarget { Id = Guid.NewGuid(), MissionId = mission.Id, TowerId = towerId, Sequence = 1 });
            mission.Assignments.Add(new MissionAssignment
            {
                Id = Guid.NewGuid(),
                MissionId = mission.Id,
                UserId = inspectorId,
                AssignedById = managerId,
                AssignmentRole = "INSPECTOR",
                IsRequired = true,
                Status = MissionAssignmentStatus.Active,
                ResponseStatus = MissionAssignmentResponse.Accepted
            });
            db.Missions.Add(mission);
            db.ResourceBookings.Add(new ResourceBooking
            {
                Id = Guid.NewGuid(),
                MissionId = mission.Id,
                DroneId = droneId,
                StartAt = mission.PlannedStart.Value,
                EndAt = mission.PlannedEnd.Value,
                Status = ResourceBookingStatus.Active
            });
            missionId = mission.Id;
            await db.SaveChangesAsync();
        }

        // 1. Check-in outside geofence (1.5 km away) -> rejected by Mission:CheckInGeofenceRadiusMeters (default 200m)
        await using (var db = scope.CreateContext(UserContext(inspectorId, UserRoles.Inspector)))
        {
            var lifecycle = new MissionLifecycleService(db, UserContext(inspectorId, UserRoles.Inspector));
            var farCheckIn = () => lifecycle.CheckInAsync(missionId, 10.7900, 106.7200, CancellationToken.None);
            (await farCheckIn.Should().ThrowAsync<BusinessRuleException>()).Which.Code.Should().Be("CHECKIN_OUTSIDE_GEOFENCE");

            // Check-in within 200m -> Mission transitions Confirmed -> Ready
            await lifecycle.CheckInAsync(missionId, 10.7771, 106.7056, CancellationToken.None);
        }

        // 2. Start Mission -> Ready -> InProgress, UAV FlightStatus -> Flying
        await using (var db = scope.CreateContext(UserContext(inspectorId, UserRoles.Inspector)))
        {
            var lifecycle = new MissionLifecycleService(db, UserContext(inspectorId, UserRoles.Inspector));
            await lifecycle.StartAsync(missionId, CancellationToken.None);
        }

        // The public flight-log workflow persists the explicitly submitted summary.
        Guid submittedLogId;
        double? batteryBeforeComplete;
        await using (var db = scope.CreateContext(UserContext(inspectorId, UserRoles.Inspector)))
        {
            (await db.MissionFlightLogs.AnyAsync(l => l.MissionId == missionId)).Should().BeFalse();
            batteryBeforeComplete = (await db.Uavs.SingleAsync(d => d.Id == droneId)).BatteryLevel;
            var lifecycle = new MissionLifecycleService(db, UserContext(inspectorId, UserRoles.Inspector));
            var log = await lifecycle.UploadFlightLogAsync(missionId,
                new UploadFlightLogRequest("[]", 81, 54.5, 180, "Normal"), CancellationToken.None);
            submittedLogId = log.Id;
            var readBack = await lifecycle.GetFlightLogsAsync(missionId, CancellationToken.None);
            readBack.Should().ContainSingle().Which.Id.Should().Be(submittedLogId);
        }

        // 4. Complete Mission -> InProgress -> Completed, UAV -> Idle, Booking -> Released.
        await using (var db = scope.CreateContext(UserContext(inspectorId, UserRoles.Inspector)))
        {
            db.InspectionMedia.Add(new InspectionMedia
            {
                Id = Guid.NewGuid(),
                MissionId = missionId,
                MediaType = "Image",
                Source = InspectionMedia.SourceUavFlight,
                FileUrl = "uav-media/bottomup-mf03.jpg",
                AiProcessingStatus = "Completed",
                ReviewStatus = "Pending",
                ValidationStatus = "Completed",
                CapturedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
            var lifecycle = new MissionLifecycleService(db, UserContext(inspectorId, UserRoles.Inspector));
            await lifecycle.CompleteAsync(missionId, CancellationToken.None);
        }

        await using (var db = scope.CreateContext())
        {
            var completedMission = await db.Missions.SingleAsync(m => m.Id == missionId);
            completedMission.Status.Should().Be(MissionStatus.Completed);

            var uav = await db.Uavs.SingleAsync(d => d.Id == droneId);
            uav.FlightStatus.Should().Be(DroneStatus.Idle);
            uav.BatteryLevel.Should().Be(batteryBeforeComplete);

            var booking = await db.ResourceBookings.SingleAsync(b => b.MissionId == missionId);
            booking.Status.Should().Be(ResourceBookingStatus.Released);

            var flightLog = await db.MissionFlightLogs.SingleAsync(l => l.MissionId == missionId);
            flightLog.Id.Should().Be(submittedLogId);
            flightLog.MinBatteryRecorded.Should().Be(81);
            flightLog.MaxAltitudeM.Should().Be(54.5);
            flightLog.FlightDurationSeconds.Should().Be(180);
        }
    }

    // =========================================================================================================
    // LEVEL 4 (MF03 -> MF04): AI Detection Review + MaintenanceTicketService + SLA Settings (không sinh EmergencyAlert)
    // =========================================================================================================
    [Fact]
    public async Task Level4_Mf03ToMf04_ConfirmEmergencyAnomaly_ShouldCreateSlaTicketWithoutLegacyAlert_AndCloseResolvesAnomaly()
    {
        await using var scope = new TestDatabaseScope(_pg);
        var tag = Mf01Seed.Tag();

        Guid regionId, towerId, missionId, anomalyId;
        await using (var db = scope.CreateContext())
        {
            var parent = new Region { Id = Guid.NewGuid(), Code = $"P-{tag}", Name = $"Province {tag}", Type = RegionTypes.Province };
            var region = new Region { Id = Guid.NewGuid(), Code = $"R-{tag}", Name = $"Region {tag}", Type = RegionTypes.Ward, ParentId = parent.Id };
            var tower = new Tower { Id = Guid.NewGuid(), RegionId = region.Id, TowerCode = $"T-{tag}-1", Geom = new Point(105.85, 21.03) { SRID = 4326 } };
            regionId = region.Id;
            towerId = tower.Id;
            db.AddRange(parent, region, tower);
            await db.SaveChangesAsync();
        }

        var managerId = await scope.SeedUserAsync(tag, UserRoles.Manager, regionId);
        var analystId = await scope.SeedUserAsync(tag, UserRoles.Analyst, regionId);
        var technicianId = await scope.SeedUserAsync(tag, UserRoles.Technician, regionId);

        await using (var db = scope.CreateContext())
        {
            // Configure custom Emergency SLA = 2 days in SystemSettings (upsert in case migration seeded default)
            var existingSla = await db.SystemSettings.FirstOrDefaultAsync(s => s.Key == SettingKeys.MaintenanceEmergencySlaDays);
            if (existingSla != null)
            {
                existingSla.Value = "2";
            }
            else
            {
                db.SystemSettings.Add(new SystemSetting
                {
                    Id = Guid.NewGuid(),
                    Key = SettingKeys.MaintenanceEmergencySlaDays,
                    Value = "2",
                    Category = "MAINTENANCE",
                    DataType = "int"
                });
            }

            var category = new DefectCategory
            {
                CategoryCode = $"WF-{tag}",
                CategoryName = "Wildfire / Flashover",
                Description = "Critical flashover hazard",
                SeverityWeight = 5.0,
                IsEmergencyClass = true
            };
            var mission = new Mission
            {
                Id = Guid.NewGuid(),
                MissionCode = $"MS-{tag}",
                Title = $"Inspection {tag}",
                ManagerId = managerId,
                RegionId = regionId,
                Status = MissionStatus.Completed
            };
            mission.Assignments.Add(new MissionAssignment
            {
                Id = Guid.NewGuid(),
                MissionId = mission.Id,
                UserId = analystId,
                AssignedById = managerId,
                AssignmentRole = "ANALYST",
                Status = MissionAssignmentStatus.Active,
                ResponseStatus = MissionAssignmentResponse.Accepted
            });
            var media = new InspectionMedia
            {
                Id = Guid.NewGuid(),
                MissionId = mission.Id,
                TowerId = towerId,
                MediaType = "Image",
                FileUrl = $"/images/{tag}.jpg",
                ValidationStatus = "PendingReview",
                CapturedAt = DateTime.UtcNow
            };
            var run = new AIAnalysisRun
            {
                Id = Guid.NewGuid(),
                MediaId = media.Id,
                ExecutionLocation = AIAnalysisRun.Cloud,
                ModelName = "RF-DETR",
                Status = AIAnalysisStatus.Completed
            };
            db.AddRange(category, mission, media, run);
            await db.SaveChangesAsync();

            var anomaly = new DetectedAnomaly
            {
                Id = Guid.NewGuid(),
                MediaId = media.Id,
                AnalysisRunId = run.Id,
                TowerId = towerId,
                CategoryId = category.Id,
                BoundingBox = """{"x":0.1,"y":0.1,"width":0.2,"height":0.2}""",
                ConfidenceScore = 0.96,
                ValidationStatus = "InReview"
            };
            db.DetectedAnomalies.Add(anomaly);
            await db.SaveChangesAsync();

            missionId = mission.Id;
            anomalyId = anomaly.Id;
        }

        // 1. Assigned Analyst confirms the emergency anomaly -> Open MaintenanceTicket with 2-day SLA (no legacy EmergencyAlert, FR-013)
        Guid ticketId;
        await using (var db = scope.CreateContext(UserContext(analystId, UserRoles.Analyst)))
        {
            var lifecycle = new MissionLifecycleService(db, UserContext(analystId, UserRoles.Analyst));
            var reviewResult = await lifecycle.ReviewDetectionAsync(
                missionId,
                anomalyId,
                new ReviewDetectionRequest(
                    Status: "Confirmed",
                    ReviewNotes: "Confirmed severe flashover risk on insulator",
                    OverrideSeverity: "Critical"),
                CancellationToken.None);

            reviewResult.Status.Should().Be("Confirmed");
            Guid.TryParse(reviewResult.MaintenanceTaskId, out ticketId).Should().BeTrue();
        }

        await using (var db = scope.CreateContext())
        {
            db.Model.GetEntityTypes().Should().NotContain(entity => entity.GetTableName() == "EmergencyAlerts");

            var ticket = await db.MaintenanceTickets.SingleAsync(t => t.Id == ticketId);
            ticket.Status.Should().Be(TicketStatus.Open);
            ticket.Priority.Should().Be(TicketPriority.Emergency);
            ticket.DueDate.Should().BeCloseTo(DateTime.UtcNow.AddDays(2), TimeSpan.FromMinutes(2));
        }

        // 2. Manager assigns MaintenanceTicket to Technician (Open -> Assigned)
        await using (var db = scope.CreateContext(UserContext(managerId, UserRoles.Manager)))
        {
            var ticketService = new MaintenanceTicketService(db, UserContext(managerId, UserRoles.Manager));
            var assignedDto = await ticketService.AssignTechnicianAsync(
                ticketId,
                new AssignTechnicianRequest { TechnicianId = technicianId });
            assignedDto.Status.Should().Be("Assigned");
        }

        // 3. Technician starts repair (Assigned -> InProgress), uploads proof, and requests verification (InProgress -> PendingVerification)
        await using (var db = scope.CreateContext(UserContext(technicianId, UserRoles.Technician)))
        {
            var ticketService = new MaintenanceTicketService(db, UserContext(technicianId, UserRoles.Technician));
            (await ticketService.UpdateTicketStatusAsync(ticketId, "InProgress")).Status.Should().Be("InProgress");

            db.MaintenanceProofs.Add(new MaintenanceProof
            {
                Id = Guid.NewGuid(),
                TicketId = ticketId,
                UploadedBy = technicianId,
                ProofType = "After",
                FileUrl = $"uav-media/proof-{tag}.jpg",
                TechnicianNotes = "Replaced damaged insulator"
            });
            // FR-014: gửi nghiệm thu cần đủ ảnh trước và sau khi sửa.
            db.MaintenanceProofs.Add(new MaintenanceProof
            {
                Id = Guid.NewGuid(),
                TicketId = ticketId,
                UploadedBy = technicianId,
                ProofType = MaintenanceProof.ProofTypeBefore,
                FileUrl = $"uav-media/before-{tag}.jpg",
                TechnicianNotes = "Damaged insulator before repair"
            });
            await db.SaveChangesAsync();

            (await ticketService.UpdateTicketStatusAsync(ticketId, new UpdateTicketStatusRequest
            {
                Status = "PendingVerification",
                RootCause = "Broken insulator due to flashover stress",
                CorrectiveAction = "Replaced 110kV suspension insulator string cleanly",
                ExecutionMethod = "PowerCut",
                ActualCompletedAt = DateTime.UtcNow
            })).Status.Should().Be("PendingVerification");
        }

        // 4. Manager verifies & closes ticket (PendingVerification -> Closed) -> Anomaly automatically transitions Confirmed -> Resolved
        await using (var db = scope.CreateContext(UserContext(managerId, UserRoles.Manager)))
        {
            var ticketService = new MaintenanceTicketService(db, UserContext(managerId, UserRoles.Manager));
            var closedDto = await ticketService.CloseTicketAsync(ticketId, new CloseMaintenanceTicketRequest
            {
                VerificationNotes = "Verified before and after repair photos"
            });
            closedDto.Status.Should().Be("Closed");
        }

        await using (var db = scope.CreateContext())
        {
            var resolvedAnomaly = await db.DetectedAnomalies.SingleAsync(a => a.Id == anomalyId);
            resolvedAnomaly.ValidationStatus.Should().Be("Resolved");

            var slaSetting = await db.SystemSettings.FirstOrDefaultAsync(s => s.Key == SettingKeys.MaintenanceEmergencySlaDays);
            if (slaSetting != null)
            {
                slaSetting.Value = "1";
                await db.SaveChangesAsync();
            }
        }
    }

    // =========================================================================================================
    // LEVEL 6 (MF01): FlightControllerService + DroneTechnicalInspectionService Hardware UID Pairing Guard
    // =========================================================================================================
    [Fact]
    public async Task Level6_Mf01_FlightControllerPairing_AndTechnicalInspection_ShouldEnforceHardwareUidMatch()
    {
        await using var scope = new TestDatabaseScope(_pg);
        var tag = Mf01Seed.Tag();

        Guid regionId, droneAId, droneBId;
        var fcUid = $"FC-STM32-{tag}".ToUpperInvariant();
        await using (var db = scope.CreateContext())
        {
            var parent = new Region { Id = Guid.NewGuid(), Code = $"P-{tag}", Name = $"Province {tag}", Type = RegionTypes.Province };
            var region = new Region { Id = Guid.NewGuid(), Code = $"R-{tag}", Name = $"Region {tag}", Type = RegionTypes.Ward, ParentId = parent.Id };
            var droneA = new Uav
            {
                Id = Guid.NewGuid(),
                UavCode = $"UAV-A-{tag}",
                Name = "M300-A",
                Model = "DJI M300",
                SerialNumber = $"SN-A-{tag}",
                AssignedRegionId = region.Id,
                OperationalStatus = DroneOperationalStatus.Available,
                TechnicalHealth = TechnicalHealth.Unknown,
                BatteryLevel = 95
            };
            var droneB = new Uav
            {
                Id = Guid.NewGuid(),
                UavCode = $"UAV-B-{tag}",
                Name = "M300-B",
                Model = "DJI M300",
                SerialNumber = $"SN-B-{tag}",
                AssignedRegionId = region.Id,
                OperationalStatus = DroneOperationalStatus.Available,
                TechnicalHealth = TechnicalHealth.Unknown,
                BatteryLevel = 95
            };
            regionId = region.Id;
            droneAId = droneA.Id;
            droneBId = droneB.Id;
            db.AddRange(parent, region, droneA, droneB);
            await db.SaveChangesAsync();
        }

        var technicianId = await scope.SeedUserAsync(tag, UserRoles.Technician, regionId);

        // 1. Pair hardware UID to Drone A via FlightControllerService
        await using (var db = scope.CreateContext(UserContext(technicianId, UserRoles.Technician)))
        {
            var fcService = new FlightControllerService(db, UserContext(technicianId, UserRoles.Technician));
            var paired = await fcService.PairFlightControllerAsync(
                droneAId,
                new PairFlightControllerRequest(fcUid, "Pixhawk Cube Orange", "ArduCopter 4.5.1", "Paired on bench"),
                CancellationToken.None);

            paired.DroneId.Should().Be(droneAId);
            paired.FlightControllerUid.Should().Be(fcUid);

            var resolved = await fcService.ResolveByUidAsync(fcUid, CancellationToken.None);
            resolved.Registered.Should().BeTrue();
            resolved.Drone.Should().NotBeNull();
            resolved.Drone!.Id.Should().Be(droneAId);
        }

        // 2. Submitting Technical Inspection for Drone B with Drone A's FlightController UID -> rejected with FC_DRONE_MISMATCH
        var metrics = new List<DroneMetricSubmitDto>
        {
            new("BATTERY_HEALTH", "Power", 95m, Passed: true, Critical: true, Severity: "High"),
            new("RF_LINK_QUALITY", "Comms", 90m, Passed: true, Critical: true, Severity: "High")
        };

        await using (var db = scope.CreateContext(UserContext(technicianId, UserRoles.Technician)))
        {
            var inspectionService = new DroneTechnicalInspectionService(db, UserContext(technicianId, UserRoles.Technician));

            var mismatchAct = () => inspectionService.SubmitInspectionAsync(
                new DroneInspectionSubmitRequest(droneBId, "Wrong FC plugged in", metrics, FlightControllerUid: fcUid),
                CancellationToken.None);

            (await mismatchAct.Should().ThrowAsync<BusinessRuleException>())
                .Which.Code.Should().Be("FC_DRONE_MISMATCH");

            // 3. Submitting Technical Inspection for Drone A with its paired FlightController UID -> passes and updates LastSeenAt & TechnicalHealth
            var passedInspection = await inspectionService.SubmitInspectionAsync(
                new DroneInspectionSubmitRequest(droneAId, "Matching FC verified", metrics, FlightControllerUid: fcUid),
                CancellationToken.None);

            passedInspection.Status.Should().Be(DroneTechnicalInspectionStatus.Passed);
            passedInspection.Health.Should().Be(TechnicalHealth.Healthy);
        }

        await using (var db = scope.CreateContext())
        {
            var droneA = await db.Uavs.SingleAsync(d => d.Id == droneAId);
            droneA.TechnicalHealth.Should().Be(TechnicalHealth.Healthy);

            var droneB = await db.Uavs.SingleAsync(d => d.Id == droneBId);
            droneB.TechnicalHealth.Should().Be(TechnicalHealth.Unknown);

            var binding = await db.DroneFlightControllers.SingleAsync(fc => fc.FlightControllerUid == fcUid && fc.UnpairedAt == null);
            binding.LastSeenAt.Should().NotBeNull();
            binding.LastSeenAt!.Value.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
        }
    }

    // =========================================================================================================
    // LEVEL 7 (MF04): Report Workflow (Create -> Submit -> Approve Snapshot) + GisRepository Filtering
    // =========================================================================================================
    [Fact]
    public async Task Level7_Mf04_ReportsAndGis_ShouldFilterOutSupersededAndRejectedAnomalies_AndIncludeActiveAlerts()
    {
        await using var scope = new TestDatabaseScope(_pg);
        var tag = Mf01Seed.Tag();

        Guid regionId, towerId, missionId, activeConfirmedAnomalyId, supersededAnomalyId, rejectedAnomalyId;
        await using (var db = scope.CreateContext())
        {
            var parent = new Region { Id = Guid.NewGuid(), Code = $"P-{tag}", Name = $"Province {tag}", Type = RegionTypes.Province };
            var region = new Region { Id = Guid.NewGuid(), Code = $"R-{tag}", Name = $"Region {tag}", Type = RegionTypes.Ward, ParentId = parent.Id };
            var tower = new Tower
            {
                Id = Guid.NewGuid(),
                RegionId = region.Id,
                TowerCode = $"T-{tag}-1",
                Geom = new Point(105.85, 21.03) { SRID = 4326 }
            };
            regionId = region.Id;
            towerId = tower.Id;
            db.AddRange(parent, region, tower);
            await db.SaveChangesAsync();
        }

        var managerId = await scope.SeedUserAsync(tag, UserRoles.Manager, regionId);
        var analystId = await scope.SeedUserAsync(tag, UserRoles.Analyst, regionId);

        await using (var db = scope.CreateContext())
        {
            var category = new DefectCategory
            {
                CategoryCode = $"WF-{tag}",
                CategoryName = "Wildfire / Flashover",
                Description = "Critical flashover hazard",
                SeverityWeight = 5.0,
                IsEmergencyClass = true
            };
            var mission = new Mission
            {
                Id = Guid.NewGuid(),
                MissionCode = $"MS-{tag}",
                Title = $"Completed Mission {tag}",
                ManagerId = managerId,
                RegionId = regionId,
                Status = MissionStatus.Completed
            };
            var media = new InspectionMedia
            {
                Id = Guid.NewGuid(),
                MissionId = mission.Id,
                TowerId = towerId,
                MediaType = "Image",
                FileUrl = $"/images/{tag}.jpg",
                ValidationStatus = "Reviewed",
                CapturedAt = DateTime.UtcNow
            };
            var run1 = new AIAnalysisRun
            {
                Id = Guid.NewGuid(),
                MediaId = media.Id,
                ExecutionLocation = AIAnalysisRun.Cloud,
                ModelName = "RF-DETR",
                Status = AIAnalysisStatus.Completed
            };
            var run2 = new AIAnalysisRun
            {
                Id = Guid.NewGuid(),
                MediaId = media.Id,
                ExecutionLocation = AIAnalysisRun.Cloud,
                ModelName = "RF-DETR-v2",
                Status = AIAnalysisStatus.Completed
            };
            db.AddRange(category, mission, media, run1, run2);
            await db.SaveChangesAsync();

            var activeAnomaly = new DetectedAnomaly
            {
                Id = Guid.NewGuid(),
                MediaId = media.Id,
                AnalysisRunId = run2.Id,
                TowerId = towerId,
                CategoryId = category.Id,
                BoundingBox = """{"x":0.1,"y":0.1,"width":0.2,"height":0.2}""",
                ConfidenceScore = 0.96,
                ValidationStatus = "Confirmed",
                SupersededById = null,
                Location = new Point(105.85, 21.03) { SRID = 4326 }
            };
            var supersededAnomaly = new DetectedAnomaly
            {
                Id = Guid.NewGuid(),
                MediaId = media.Id,
                AnalysisRunId = run1.Id,
                TowerId = towerId,
                CategoryId = category.Id,
                BoundingBox = """{"x":0.1,"y":0.1,"width":0.2,"height":0.2}""",
                ConfidenceScore = 0.88,
                ValidationStatus = "InReview",
                SupersededById = activeAnomaly.Id,
                Location = new Point(105.85, 21.03) { SRID = 4326 }
            };
            var rejectedAnomaly = new DetectedAnomaly
            {
                Id = Guid.NewGuid(),
                MediaId = media.Id,
                AnalysisRunId = run2.Id,
                TowerId = towerId,
                CategoryId = category.Id,
                BoundingBox = """{"x":0.6,"y":0.6,"width":0.2,"height":0.2}""",
                ConfidenceScore = 0.65,
                ValidationStatus = "Rejected",
                SupersededById = null,
                Location = new Point(105.851, 21.031) { SRID = 4326 }
            };
            db.DetectedAnomalies.AddRange(activeAnomaly, supersededAnomaly, rejectedAnomaly);
            await db.SaveChangesAsync();

            missionId = mission.Id;
            activeConfirmedAnomalyId = activeAnomaly.Id;
            supersededAnomalyId = supersededAnomaly.Id;
            rejectedAnomalyId = rejectedAnomaly.Id;
        }

        // 1. GisRepository.GetInfrastructureAsync filters out superseded anomalies (BE-REQ-228: không còn lớp alerts[])
        await using (var db = scope.CreateContext(UserContext(managerId, UserRoles.Manager)))
        {
            var managerCtx = UserContext(managerId, UserRoles.Manager);
            var gisRepo = new GisRepository(db, new GeographicAccessFilter(db, managerCtx));
            var gisData = await gisRepo.GetInfrastructureAsync(new GisInfrastructureQuery(regionId), CancellationToken.None);

            gisData.Towers.Should().Contain(t => t.Id == towerId);
            gisData.Anomalies.Select(a => a.Id).Should().Contain(activeConfirmedAnomalyId);
            gisData.Anomalies.Select(a => a.Id).Should().NotContain(supersededAnomalyId);
            gisData.Anomalies.Single(a => a.Id == activeConfirmedAnomalyId).IsEmergency.Should().BeTrue();
        }

        // 2. Report Workflow: Analyst creates Draft report -> Submits for approval (Pending) -> Manager approves (Approved + frozen Snapshot)
        Guid reportId;
        await using (var db = scope.CreateContext(UserContext(analystId, UserRoles.Analyst)))
        {
            var uow = new UnitOfWork(db);
            var reportRepo = new ReportRepository(db);
            var regionRepo = new RegionRepository(db);
            var missionRepo = new MissionRepository(db);
            var analystCtx = UserContext(analystId, UserRoles.Analyst);

            var createHandler = new CreateReportCommandHandler(uow, reportRepo, regionRepo, missionRepo, analystCtx);
            var draftDto = await createHandler.Handle(
                new CreateReportCommand(
                    Title: $"Report {tag}",
                    Type: "Defect",
                    RegionId: regionId,
                    MissionIds: new List<Guid> { missionId },
                    Description: "Post-reanalysis inspection report",
                    DateFrom: null,
                    DateTo: null),
                CancellationToken.None);

            reportId = draftDto.Id;
            draftDto.Status.Should().Be("draft");
            draftDto.DefectCount.Should().Be(1); // Only the 1 active Confirmed anomaly is counted (superseded & rejected excluded)!

            var submitHandler = new SubmitReportCommandHandler(uow, reportRepo, analystCtx);
            var pendingDto = await submitHandler.Handle(new SubmitReportCommand(reportId), CancellationToken.None);
            pendingDto.Status.Should().Be("pending");
        }

        await using (var db = scope.CreateContext(UserContext(managerId, UserRoles.Manager)))
        {
            var uow = new UnitOfWork(db);
            var reportRepo = new ReportRepository(db);
            var userRepo = new UserRepository(db);
            var managerCtx = UserContext(managerId, UserRoles.Manager);

            var approveHandler = new ApproveReportCommandHandler(uow, reportRepo, managerCtx, userRepo);
            var approvedDto = await approveHandler.Handle(new ApproveReportCommand(reportId), CancellationToken.None);

            approvedDto.Status.Should().Be("approved");
            approvedDto.DefectCount.Should().Be(1);
            approvedDto.HasSnapshot.Should().BeTrue();
        }

        await using (var db = scope.CreateContext())
        {
            var storedReport = await db.Reports.SingleAsync(r => r.Id == reportId);
            storedReport.Status.Should().Be(ReportStatus.Approved);
            storedReport.Snapshot.Should().NotBeNullOrWhiteSpace();
            storedReport.Snapshot.Should().Contain(activeConfirmedAnomalyId.ToString());
            storedReport.Snapshot.Should().NotContain(supersededAnomalyId.ToString());
            storedReport.Snapshot.Should().NotContain(rejectedAnomalyId.ToString());
        }
    }

}
