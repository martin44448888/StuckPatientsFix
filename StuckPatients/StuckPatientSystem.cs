using System.Collections.Generic;
using System.Text;
using Game;
using Game.Citizens;
using Game.Common;
using Game.Simulation;
using Game.Tools;
using Game.UI;
using Unity.Collections;
using Unity.Entities;
using CitizenPurpose = Game.Citizens.Purpose;
using Hospital = Game.Buildings.Hospital;
using Patient = Game.Buildings.Patient;
using DeathcareFacility = Game.Buildings.DeathcareFacility;
using PropertyRenter = Game.Buildings.PropertyRenter;

namespace StuckPatients
{
    /// <summary>
    /// Works around the base-game bug described in the Paradox bug report
    /// "Deceased Cims do not get an order to pick up" (confirmed, no ETA):
    ///
    /// 1. A cim recovers while a Hospital trip is still pending. HealthProblemSystem removes
    ///    HealthProblem + TravelPurpose but leaves the trip, so the cim goes to hospital anyway.
    /// 2. On arrival CitizenTravelPurposeSystem sets purpose InHospital and registers the cim
    ///    as a patient without checking for a HealthProblem.
    /// 3. HospitalAISystem drops patients without a HealthProblem from its Patient buffer,
    ///    but leaves TravelPurpose = InHospital. CitizenBehaviorSystem ignores cims that
    ///    have a TravelPurpose, so the cim never leaves.
    /// 4. When that cim dies, the hospital doesn't process it (not in the Patient buffer)
    ///    and HealthProblemSystem sends no hearse (the hospital "can process corpses").
    ///
    /// Fixes:
    /// - Living: InHospital + no HealthProblem -> remove TravelPurpose (what HealthProblemSystem
    ///   would have done), so normal behavior resumes and the cim walks out.
    /// - Dead + not on the hospital's patient list -> add Deleted, exactly as HospitalAISystem
    ///   does for dead patients it does process.
    /// </summary>
    public partial class StuckPatientSystem : GameSystemBase
    {
        public enum StuckAction { None, Scan, RemoveDead, ReleaseLiving }

        // Short-term state: reset on every city load.
        private static StuckAction s_Pending = StuckAction.None;
        public static string LastSummary { get; private set; } = "No scan yet.";
        public static void Request(StuckAction action) => s_Pending = action;

        private const uint kAutoRemoveIntervalFrames = 32768; // ~3 in-game hours (262144 frames per day)
        private const uint kPreventIntervalFrames = 1024;     // cheap check, ~every 6 in-game minutes
        private const uint kFirstAutoRemoveDelayFrames = 2048; // first cleanup ~10 in-game minutes after load
        private const int kMaxListedPerHospital = 50;

        private SimulationSystem m_SimulationSystem;
        private NameSystem m_NameSystem;
        private EntityQuery m_CitizensInBuildingsQuery;
        private EntityQuery m_HealthProblemQuery;
        private EntityQuery m_HealthyWithPurposeQuery;
        private uint m_LastAutoRemoveFrame;
        private uint m_LastPreventFrame;
        private int m_PreventedThisSession;

        private sealed class HospitalInfo
        {
            public Entity Hospital;
            public readonly HashSet<Entity> Listed = new HashSet<Entity>();
            public readonly List<Entity> DeadUnlisted = new List<Entity>();  // the bug: never collected
            public readonly List<Entity> Healthy = new List<Entity>();       // the bug: InHospital, no HealthProblem
            public int DeadListed;   // normal: hospital will process them
            public int SickUnlisted; // usually mid-admission; reported only, never touched
            public int OkPatients, Workers, Other;
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_SimulationSystem = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_NameSystem = World.GetOrCreateSystemManaged<NameSystem>();

            m_CitizensInBuildingsQuery = GetEntityQuery(
                ComponentType.ReadOnly<Citizen>(),
                ComponentType.ReadOnly<CurrentBuilding>(),
                ComponentType.Exclude<Deleted>(),
                ComponentType.Exclude<Temp>());

            m_HealthProblemQuery = GetEntityQuery(
                ComponentType.ReadOnly<Citizen>(),
                ComponentType.ReadOnly<HealthProblem>(),
                ComponentType.Exclude<Deleted>(),
                ComponentType.Exclude<Temp>());

            // Candidates for the stuck state: have a purpose and a building, but no HealthProblem.
            m_HealthyWithPurposeQuery = GetEntityQuery(
                ComponentType.ReadOnly<Citizen>(),
                ComponentType.ReadOnly<TravelPurpose>(),
                ComponentType.ReadOnly<CurrentBuilding>(),
                ComponentType.Exclude<HealthProblem>(),
                ComponentType.Exclude<Deleted>(),
                ComponentType.Exclude<Temp>());
        }

        protected override void OnGameLoadingComplete(Colossal.Serialization.Entities.Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            s_Pending = StuckAction.None;
            LastSummary = Mod.VersionSupported
                ? "No scan yet."
                : $"Fixes disabled: built for game {string.Join(" / ", Mod.kSupportedGameVersions)}, running {Mod.RunningGameVersion}. Scan still works.";
            // First auto-remove pass runs shortly after load (kFirstAutoRemoveDelayFrames),
            // then every kAutoRemoveIntervalFrames. Unsigned wrap-around is intentional.
            m_LastAutoRemoveFrame = m_SimulationSystem.frameIndex - kAutoRemoveIntervalFrames + kFirstAutoRemoveDelayFrames;
            m_LastPreventFrame = m_SimulationSystem.frameIndex;
            m_PreventedThisSession = 0;
        }

        protected override void OnUpdate()
        {
            Setting s = Mod.Settings;
            uint frame = m_SimulationSystem.frameIndex;

            // Unsupported game version: only the read-only scan runs. No fixes, no prevention.
            if (!Mod.VersionSupported)
            {
                StuckAction pending = s_Pending;
                s_Pending = StuckAction.None;
                if (pending != StuckAction.None)
                    Run(removeDead: false, releaseLiving: false, verbose: true);
                return;
            }

            // Continuous prevention: release healthy cims stuck as InHospital as soon as they appear.
            if (s != null && s.PreventStuck && frame - m_LastPreventFrame >= kPreventIntervalFrames)
            {
                m_LastPreventFrame = frame;
                int n = ReleaseAllHealthyInHospital();
                if (n > 0)
                {
                    m_PreventedThisSession += n;
                    Mod.log.Info($"Prevention: released {n} healthy cims stuck as InHospital (session total {m_PreventedThisSession}).");
                }
            }

            StuckAction action = s_Pending;
            s_Pending = StuckAction.None;

            bool autoRemove = false;
            if (action == StuckAction.None && s != null && s.AutoRemoveDead &&
                frame - m_LastAutoRemoveFrame >= kAutoRemoveIntervalFrames)
            {
                m_LastAutoRemoveFrame = frame;
                autoRemove = true;
            }
            if (action == StuckAction.None && !autoRemove) return;

            Run(removeDead: action == StuckAction.RemoveDead || autoRemove,
                releaseLiving: action == StuckAction.ReleaseLiving,
                verbose: !autoRemove);
        }

        private void Run(bool removeDead, bool releaseLiving, bool verbose)
        {
            var hospitals = new Dictionary<Entity, HospitalInfo>();
            var deadHomes = new HashSet<Entity>();

            // ---- Pass 1: collect (no structural changes) ----
            using (NativeArray<Entity> citizens = m_CitizensInBuildingsQuery.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity c in citizens)
                {
                    Entity b = EntityManager.GetComponentData<CurrentBuilding>(c).m_CurrentBuilding;
                    if (!IsHospital(b)) continue;

                    if (!hospitals.TryGetValue(b, out HospitalInfo info))
                    {
                        info = new HospitalInfo { Hospital = b };
                        if (EntityManager.HasBuffer<Patient>(b))
                        {
                            DynamicBuffer<Patient> buf = EntityManager.GetBuffer<Patient>(b, true);
                            for (int i = 0; i < buf.Length; i++) info.Listed.Add(buf[i].m_Patient);
                        }
                        hospitals[b] = info;
                    }

                    bool hasHp = EntityManager.HasComponent<HealthProblem>(c);
                    bool dead = hasHp &&
                        (EntityManager.GetComponentData<HealthProblem>(c).m_Flags & HealthProblemFlags.Dead) != 0;
                    CitizenPurpose purpose = GetPurpose(c);
                    bool listed = info.Listed.Contains(c);

                    if (dead)
                    {
                        if (listed) { info.DeadListed++; continue; }
                        info.DeadUnlisted.Add(c);
                        Entity home = GetHome(c);
                        if (home != Entity.Null) deadHomes.Add(home);
                    }
                    else if (listed) info.OkPatients++;
                    else if (purpose == CitizenPurpose.Working) info.Workers++; // hospital staff on shift
                    else if (!hasHp && purpose == CitizenPurpose.InHospital) info.Healthy.Add(c);
                    else if (hasHp && (purpose == CitizenPurpose.Hospital || purpose == CitizenPurpose.InHospital)) info.SickUnlisted++;
                    else info.Other++;
                }
            }

            // ---- City-wide dead breakdown ----
            int deadTotal = 0, deadInHospital = 0, deadInDeathcare = 0, deadElsewhere = 0, deadNoBuilding = 0;
            using (NativeArray<Entity> sick = m_HealthProblemQuery.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity c in sick)
                {
                    if ((EntityManager.GetComponentData<HealthProblem>(c).m_Flags & HealthProblemFlags.Dead) == 0) continue;
                    deadTotal++;
                    if (!EntityManager.HasComponent<CurrentBuilding>(c)) { deadNoBuilding++; continue; }
                    Entity b = EntityManager.GetComponentData<CurrentBuilding>(c).m_CurrentBuilding;
                    if (IsHospital(b)) deadInHospital++;
                    else if (b != Entity.Null && EntityManager.Exists(b) && EntityManager.HasComponent<DeathcareFacility>(b)) deadInDeathcare++;
                    else deadElsewhere++;
                }
            }

            // ---- Report ----
            int totalDead = 0, totalHealthy = 0;
            var sb = new StringBuilder();
            sb.AppendLine("==== Stuck Patients scan ====");
            foreach (HospitalInfo info in hospitals.Values)
            {
                totalDead += info.DeadUnlisted.Count;
                totalHealthy += info.Healthy.Count;
                if (!verbose && info.DeadUnlisted.Count == 0 && info.Healthy.Count == 0) continue;

                sb.AppendLine($"Hospital '{SafeName(info.Hospital)}' {info.Hospital}: " +
                              $"patient list={info.Listed.Count} (alive {info.OkPatients}, dead awaiting processing {info.DeadListed}), " +
                              $"STUCK DEAD={info.DeadUnlisted.Count}, STUCK HEALTHY={info.Healthy.Count}, " +
                              $"sick not yet registered={info.SickUnlisted}, staff on shift={info.Workers}, other={info.Other}");
                if (verbose)
                {
                    AppendCitizens(sb, "  stuck dead", info.DeadUnlisted);
                    AppendCitizens(sb, "  stuck healthy", info.Healthy);
                }
            }
            sb.AppendLine($"City-wide dead: {deadTotal} (in hospitals {deadInHospital}, in deathcare {deadInDeathcare}, " +
                          $"other buildings {deadElsewhere}, no building/in vehicle {deadNoBuilding})");
            sb.AppendLine($"Homes with a dead resident stuck in a hospital: {deadHomes.Count}");
            sb.AppendLine($"Prevention releases this session: {m_PreventedThisSession}");

            // ---- Pass 2: fixes ----
            int removed = 0, released = 0;
            if (removeDead)
                foreach (HospitalInfo info in hospitals.Values)
                    foreach (Entity c in info.DeadUnlisted)
                        if (EntityManager.Exists(c)) { EntityManager.AddComponent<Deleted>(c); removed++; }

            if (releaseLiving)
                foreach (HospitalInfo info in hospitals.Values)
                    foreach (Entity c in info.Healthy)
                        if (ReleaseHealthy(c, info.Hospital)) released++;

            if (removeDead) sb.AppendLine($"Removed {removed} stuck dead cims.");
            if (releaseLiving) sb.AppendLine($"Released {released} stuck healthy cims.");

            if (verbose || removed > 0 || released > 0) Mod.log.Info(sb.ToString());

            LastSummary = $"{hospitals.Count} hospitals: {totalDead} stuck dead, {totalHealthy} stuck healthy, " +
                          $"{deadHomes.Count} homes affected" +
                          (removeDead ? $", removed {removed}" : "") +
                          (releaseLiving ? $", released {released}" : "");
        }

        /// <summary>Prevention pass: healthy cims with purpose InHospital at a hospital.</summary>
        private int ReleaseAllHealthyInHospital()
        {
            int released = 0;
            using (NativeArray<Entity> citizens = m_HealthyWithPurposeQuery.ToEntityArray(Allocator.Temp))
            {
                // Collect first, then make structural changes.
                var stuck = new List<(Entity citizen, Entity hospital)>();
                foreach (Entity c in citizens)
                {
                    if (EntityManager.GetComponentData<TravelPurpose>(c).m_Purpose != CitizenPurpose.InHospital) continue;
                    Entity b = EntityManager.GetComponentData<CurrentBuilding>(c).m_CurrentBuilding;
                    if (IsHospital(b)) stuck.Add((c, b));
                }
                foreach (var (c, b) in stuck)
                    if (ReleaseHealthy(c, b)) released++;
            }
            return released;
        }

        /// <summary>
        /// Same cleanup HealthProblemSystem does on recovery: drop the purpose so
        /// CitizenBehaviorSystem picks the cim up again and it walks out.
        /// </summary>
        private bool ReleaseHealthy(Entity citizen, Entity hospital)
        {
            if (!EntityManager.Exists(citizen) || EntityManager.HasComponent<HealthProblem>(citizen)) return false;
            RemoveFromPatientList(citizen, hospital);
            if (EntityManager.HasComponent<TravelPurpose>(citizen))
            {
                EntityManager.RemoveComponent<TravelPurpose>(citizen);
                return true;
            }
            return false;
        }

        private bool IsHospital(Entity b) =>
            b != Entity.Null && EntityManager.Exists(b) && EntityManager.HasComponent<Hospital>(b);

        private CitizenPurpose GetPurpose(Entity c) =>
            EntityManager.HasComponent<TravelPurpose>(c)
                ? EntityManager.GetComponentData<TravelPurpose>(c).m_Purpose
                : CitizenPurpose.None;

        private Entity GetHome(Entity citizen)
        {
            if (!EntityManager.HasComponent<HouseholdMember>(citizen)) return Entity.Null;
            Entity hh = EntityManager.GetComponentData<HouseholdMember>(citizen).m_Household;
            if (hh == Entity.Null || !EntityManager.Exists(hh) || !EntityManager.HasComponent<PropertyRenter>(hh)) return Entity.Null;
            return EntityManager.GetComponentData<PropertyRenter>(hh).m_Property;
        }

        private void RemoveFromPatientList(Entity citizen, Entity hospital)
        {
            if (!EntityManager.Exists(hospital) || !EntityManager.HasBuffer<Patient>(hospital)) return;
            DynamicBuffer<Patient> buf = EntityManager.GetBuffer<Patient>(hospital);
            for (int i = buf.Length - 1; i >= 0; i--)
                if (buf[i].m_Patient == citizen) buf.RemoveAt(i);
        }

        private void AppendCitizens(StringBuilder sb, string label, List<Entity> list)
        {
            int n = System.Math.Min(list.Count, kMaxListedPerHospital);
            for (int i = 0; i < n; i++)
            {
                Entity c = list[i];
                Entity home = GetHome(c);
                string homeText = home == Entity.Null ? "homeless" : $"home '{SafeName(home)}' {home}";
                string flags = EntityManager.HasComponent<HealthProblem>(c)
                    ? EntityManager.GetComponentData<HealthProblem>(c).m_Flags.ToString() : "none";
                sb.AppendLine($"{label}: {SafeName(c)} {c} purpose={GetPurpose(c)} health={flags} {homeText}");
            }
            if (list.Count > n) sb.AppendLine($"{label}: ... and {list.Count - n} more");
        }

        private string SafeName(Entity e)
        {
            try { return m_NameSystem.GetRenderedLabelName(e); }
            catch { return "?"; }
        }
    }
}
