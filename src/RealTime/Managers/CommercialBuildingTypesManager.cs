namespace RealTime.Managers
{
    using RealTime.Utils;
    using ColossalFramework.UI;
    using RealTime.CustomAI;
    using RealTime.GameConnection;
    using RealTime.Localization;
    using RealTime.Utils.UIUtils;
    using SkyTools.Localization;
    using UnityEngine;

    internal static class CommercialBuildingTypesManager
    {
        private static bool isUpdatingCommercialBuildingTypeDropdown;

        internal static SyncDictionary<ushort, CommercialBuildingType> CommercialBuildingTypes;

        internal static void Init() => CommercialBuildingTypes ??= [];

        internal static void Deinit() => CommercialBuildingTypes = [];

        internal static bool CommercialBuildingTypeExist(ushort buildingID) => CommercialBuildingTypes.ContainsKey(buildingID);

        internal static CommercialBuildingType GetCommercialBuildingType(ushort buildingID) => !CommercialBuildingTypes.TryGetValue(buildingID, out var commercialBuildingType) ? default : commercialBuildingType;

        internal static void CreateCommercialBuildingType(ushort buildingID, CommercialBuildingType type)
        {
            if (!CommercialBuildingTypes.TryGetValue(buildingID, out _))
            {
                CommercialBuildingTypes.TryAdd(buildingID, type);
            }
        }

        internal static void SetCommercialBuildingType(ushort buildingID, CommercialBuildingType type) => CommercialBuildingTypes[buildingID] = type;

        internal static void RemoveCommercialBuildingType(ushort buildingID) => CommercialBuildingTypes.Remove(buildingID);

        internal static void CommercialBuildingTypeDropdownVisibility(ushort buildingID, ref UIDropDown panel)
        {
            if (BuildingManagerConnection.IsAllowedCommercialBuildingType(buildingID) && CommercialBuildingTypeExist(buildingID))
            {
                int commercialBuildingTypeIndex = ConvertFlagsToIndex(GetCommercialBuildingType(buildingID));
                if (commercialBuildingTypeIndex != panel.selectedIndex)
                {
                    isUpdatingCommercialBuildingTypeDropdown = true;
                    panel.selectedIndex = commercialBuildingTypeIndex;
                    isUpdatingCommercialBuildingTypeDropdown = false;
                }
                panel.Show();
            }
            else
            {
                panel.Hide();
            }
        }

        internal static void CreateUI(UIComponent parent, ref UIDropDown panel, float xPos, float yPos, ILocalizationProvider LocalizationProvider)
        {
            if (panel == null)
            {
                panel = UIDropDowns.AddLabelledDropDown(parent, xPos, yPos, "CommercialBuildingTypeDropdown", LocalizationProvider.Translate(TranslationKeys.CommercialBuildingTypeLabel), LocalizationProvider.Translate(TranslationKeys.CommercialBuildingTypeTooltip), 220f, 24f);
                panel.textColor = new Color32(255, 255, 255, 255);
                panel.disabledTextColor = new Color32(142, 142, 142, 255);
                panel.items = [
                    LocalizationProvider.Translate(TranslationKeys.CommercialBuildingTypeShopping),
                    LocalizationProvider.Translate(TranslationKeys.CommercialBuildingTypeEntertainment),
                    LocalizationProvider.Translate(TranslationKeys.CommercialBuildingTypeFood),
                    LocalizationProvider.Translate(TranslationKeys.CommercialBuildingTypeShoppingAndEntertainment),
                    LocalizationProvider.Translate(TranslationKeys.CommercialBuildingTypeShoppingAndFood),
                    LocalizationProvider.Translate(TranslationKeys.CommercialBuildingTypeEntertainmentAndFood),
                    LocalizationProvider.Translate(TranslationKeys.CommercialBuildingTypeAll),
                ];
                panel.Hide();
            }
        }

        internal static void OnCommercialBuildingTypeDropdownIndexChanged(int value, ushort buildingID)
        {
            if (isUpdatingCommercialBuildingTypeDropdown)
            {
                return;
            }

            if (buildingID == 0)
            {
                return;
            }

            SetCommercialBuildingType(buildingID, ConvertIndexToFlags(value));
        }

        internal static CommercialBuildingType ConvertIndexToFlags(int index) => index switch
        {
            0 => CommercialBuildingType.Shopping,
            1 => CommercialBuildingType.Entertainment,
            2 => CommercialBuildingType.Food,

            // On the fly combination using bitwise OR!
            3 => CommercialBuildingType.Shopping | CommercialBuildingType.Entertainment,
            4 => CommercialBuildingType.Shopping | CommercialBuildingType.Food,
            5 => CommercialBuildingType.Entertainment | CommercialBuildingType.Food,
            6 => CommercialBuildingType.Shopping | CommercialBuildingType.Entertainment | CommercialBuildingType.Food,

            // Fallback safety
            _ => CommercialBuildingType.Shopping
        };

        internal static int ConvertFlagsToIndex(CommercialBuildingType type) => type switch
        {
            CommercialBuildingType.Shopping => 0,
            CommercialBuildingType.Entertainment => 1,
            CommercialBuildingType.Food => 2,
            CommercialBuildingType.Shopping | CommercialBuildingType.Entertainment => 3,
            CommercialBuildingType.Shopping | CommercialBuildingType.Food => 4,
            CommercialBuildingType.Entertainment | CommercialBuildingType.Food => 5,
            CommercialBuildingType.Shopping | CommercialBuildingType.Entertainment | CommercialBuildingType.Food => 6,
            _ => 0,
        };

        internal static void CommercialBuildingTypeCheck(ushort buildingID, BuildingInfo buildingInfo)
        {
            if (BuildingManagerConnection.IsAllowedCommercialBuildingType(buildingID) && !CommercialBuildingTypeExist(buildingID))
            {
                if (BuildingManagerConnection.NormalizePrefabName(buildingInfo.name).Contains("souvenir"))
                {
                    CreateCommercialBuildingType(buildingID, CommercialBuildingType.Shopping);
                }
                else if (buildingInfo.m_class.m_subService == ItemClass.SubService.CommercialLeisure || buildingInfo.m_class.m_subService == ItemClass.SubService.CommercialTourist)
                {
                    CreateCommercialBuildingType(buildingID, CommercialBuildingType.Entertainment | CommercialBuildingType.Food);
                }
                else
                {
                    CreateCommercialBuildingType(buildingID, CommercialBuildingType.Shopping | CommercialBuildingType.Food);
                }
            }

        }
    }
}
