### Terms and references

# Plain term
-brand-name = Nanotrasen

# Term with attributes
-station-type = station
    .gender = neuter
    .plural = stations

# Term that references another term
-full-brand = { -brand-name } Corporation

# Message that references a term
welcome-message = Welcome to { -brand-name }.

# Message that references another message
reference-message = See also: { simple-message }

# Message that references an attribute of another message
reference-attribute = Description: { ent-RedOxygenTank.desc }

# Term attribute used as a selector
station-gender-text =
    { -station-type.gender ->
        [neuter] It is neutral.
       *[other] It is something else.
    }

# Term with parameters
-greeting = Hello, { $name }!
use-parameterized-term = { -greeting(name: "crew") }
