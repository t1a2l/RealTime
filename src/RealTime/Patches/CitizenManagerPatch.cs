// CitizenManagerPatch.cs

namespace RealTime.Patches
{
    using ColossalFramework.Math;
    using HarmonyLib;
    using SkyTools.Tools;
    using RealTime.Core;
    using RealTime.CustomAI;
    using RealTime.Managers;

    /// <summary>
    /// A static class that provides the patch objects for the game's citizen manager.
    /// </summary>
    [HarmonyPatch]
    internal static class CitizenManagerPatch
    {
        /// <summary>
        /// Gets or sets the implementation of the <see cref="INewCitizenBehavior"/> interface.
        /// </summary>
        public static INewCitizenBehavior NewCitizenBehavior { get; set; }
  
        [HarmonyPatch(typeof(CitizenManager), "CreateCitizen",
            [typeof(uint), typeof(int), typeof(int), typeof(Randomizer)],
            [ArgumentType.Out, ArgumentType.Normal, ArgumentType.Normal, ArgumentType.Ref]
        )]
        [HarmonyPostfix]
        private static void Postfix1(ref uint citizen, bool __result)
        {
            if (!RealTimeCore.ApplyCitizenPatch)
            {
                return;
            }

            if (__result && NewCitizenBehavior != null)
            {
                // This method is called by the game in two cases only: a new child is born or a citizen joins the city.
                // So we tailor the age here.
                UpdateCitizenAge(citizen);
                UpdateCitizenEducation(citizen);
            }
        }

        [HarmonyPatch(typeof(CitizenManager), "CreateCitizen",
            [typeof(uint), typeof(int), typeof(int), typeof(Randomizer), typeof(Citizen.Gender)],
            [ArgumentType.Out, ArgumentType.Normal, ArgumentType.Normal, ArgumentType.Ref, ArgumentType.Normal]
        )]
        [HarmonyPostfix]
        private static void Postfix2(ref uint citizen, bool __result)
        {
            if (!RealTimeCore.ApplyCitizenPatch)
            {
                return;
            }

            if (__result && NewCitizenBehavior != null)
            {
                UpdateCitizenEducation(citizen);
            }
        }

        [HarmonyPatch(typeof(CitizenManager), "ReleaseCitizen")]
        [HarmonyPostfix]
        public static void ReleaseCitizen(uint citizen)
        {
            if(BankPostOfficeVisitManager.CitizenBankVisitDataExist(citizen))
            {
                BankPostOfficeVisitManager.RemoveBankVisitData(citizen);
            }
            if(BankPostOfficeVisitManager.CitizenPostOfficeVisitDataExist(citizen))
            {
                BankPostOfficeVisitManager.RemovePostOfficeVisitData(citizen);
            }
            if(TouristManager.TouristDataExist(citizen))
            {
                TouristManager.RemoveTouristData(citizen);
            }
        }


        // Diagnostic for the tester report: most bank trips lose their instance before arriving.
        // Logs who releases an instance that is on the way to a bank, with the call stack.
        [HarmonyPatch(typeof(CitizenManager), "ReleaseCitizenInstance", [typeof(ushort)])]
        [HarmonyPrefix]
        private static void ReleaseCitizenInstancePrefix(ushort instance)
        {
            if (instance == 0)
            {
                return;
            }

            var citizenManager = CitizenManager.instance;
            ref var citizenInstance = ref citizenManager.m_instances.m_buffer[instance];
            ushort targetBuilding = citizenInstance.m_targetBuilding;
            if (targetBuilding == 0 || citizenInstance.m_citizen == 0)
            {
                return;
            }

            var info = BuildingManager.instance.m_buildings.m_buffer[targetBuilding].Info;
            if (info == null || info.GetSubService() != ItemClass.SubService.PoliceDepartmentBank)
            {
                return;
            }

            ref var citizen = ref citizenManager.m_citizens.m_buffer[citizenInstance.m_citizen];
            if (citizen.CurrentLocation != Citizen.Location.Moving)
            {
                return;
            }

            Log.Debug(LogCategory.Movement, $"BankTripDebug: instance {instance} of citizen {citizenInstance.m_citizen} released on the way to bank {targetBuilding}, flags {citizenInstance.m_flags}, path {citizenInstance.m_path}{System.Environment.NewLine}{System.Environment.StackTrace}");
        }

        private static void UpdateCitizenAge(uint citizenId)
        {
            ref var citizen = ref CitizenManager.instance.m_citizens.m_buffer[citizenId];
            citizen.Age = NewCitizenBehavior.AdjustCitizenAge(citizen.Age);
        }

        private static void UpdateCitizenEducation(uint citizenId)
        {
            ref var citizen = ref CitizenManager.instance.m_citizens.m_buffer[citizenId];
            var newEducation = NewCitizenBehavior.GetEducation(citizen.Age, citizen.EducationLevel);
            citizen.Education3 = newEducation == Citizen.Education.ThreeSchools;
            citizen.Education2 = newEducation == Citizen.Education.TwoSchools || newEducation == Citizen.Education.ThreeSchools;
            citizen.Education1 = newEducation != Citizen.Education.Uneducated;
        }

    }
}
