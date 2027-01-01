obs = obslua

function script_description()
    return [[Tim Stream Tools — безопасное ручное обновление всех браузерных источников OBS.

Откройте свойства скрипта и нажмите «Обновить браузерные источники». Сцены и адреса источников не меняются.]]
end

local function refresh_browser_sources(props, property)
    local sources = obs.obs_enum_sources()
    if sources == nil then return false end

    for _, source in ipairs(sources) do
        if obs.obs_source_get_unversioned_id(source) == "browser_source" then
            local source_properties = obs.obs_source_properties(source)
            if source_properties ~= nil then
                local refresh = obs.obs_properties_get(source_properties, "refreshnocache")
                if refresh ~= nil then
                    obs.obs_property_button_clicked(refresh, source)
                end
                obs.obs_properties_destroy(source_properties)
            end
        end
    end

    obs.source_list_release(sources)
    return true
end

function script_properties()
    local properties = obs.obs_properties_create()
    obs.obs_properties_add_button(properties, "refresh_all", "Обновить браузерные источники", refresh_browser_sources)
    return properties
end
