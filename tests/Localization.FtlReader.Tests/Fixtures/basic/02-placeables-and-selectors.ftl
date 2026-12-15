# Acceptance case (doc 18.1): text AFTER a placeable must not be lost
sample = Before { $value } after the placeable.

# Several placeables in one value
multi-placeable = { $a } met { $b } near { $place }.

# Nested placeable
nested-placeable = Outer { { $inner } } text.

# Selector with default variant and text after the closing brace
humanoid-character-profile-summary =
    This is {$ent}. {GENDER($ent) ->
        [male] He is
        [female] She is
        *[other] They are
    } {$age} years old.

# Numeric selector with plural categories
items-count =
    { $count ->
        [one] { $count } item
       *[other] { $count } items
    }

# Selector nested inside a variant
nested-selector =
    { $kind ->
        [a]
            { $size ->
                [big] Big A
               *[small] Small A
            }
       *[other] Something else
    }

# Function with named arguments
formatted-number = Cost: { NUMBER($amount, minimumFractionDigits: 2) } credits

# String literal placeable
literal-placeable = Say { "hello" } to everyone.

# Escaped braces through string literals
escaped-braces = Curly { "{" } and { "}" } braces.
