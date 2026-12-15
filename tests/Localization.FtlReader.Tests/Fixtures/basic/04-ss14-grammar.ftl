### SS14-specific grammar helpers.
### Arguments of CONJUGATE-BASIC are language forms and may be translated;
### function names and variables must be preserved.

# Doc 5.6 example
conjugate-basic-sample = { $ent } { CONJUGATE-BASIC($ent, "run", "runs") } away.

# Several SS14 functions in one message
grammar-mix = { THE($ent) } { CONJUGATE-BE($ent) } holding { POSS-PRONOUN($ent) } { $item }.

# Pronoun helpers
pronoun-sample = { SUBJECT($ent) } looked at { OBJECT($ent) } and { REFLEXIVE($ent) }.

# Indefinite article helper
indefinite-sample = You see { INDEFINITE($ent) }.

# Formatting markup (SS14 rich text tags)
markup-sample = This is [bold]important[/bold] and [color=red]dangerous[/color].

# Markup with variables inside tags
markup-variable = [color={ $color }]{ $name }[/color] has arrived.
