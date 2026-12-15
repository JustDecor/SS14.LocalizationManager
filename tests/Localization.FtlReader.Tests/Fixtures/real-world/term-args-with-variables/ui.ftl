-damage-popup-component-type = { $setting ->
    [a] A
   *[b] B
}
-air-alarm-state-name = state
-edible-satiated = satiated

damage-popup-component-switched = Target set to type: { -damage-popup-component-type(setting: $setting) }
air-alarm-ui-window-listing-title = {$address} : {-air-alarm-state-name(state:$state)}
edible-nom = Nom. {$flavors}{ -edible-satiated(satiated: $satiated, verb: "eat") }
