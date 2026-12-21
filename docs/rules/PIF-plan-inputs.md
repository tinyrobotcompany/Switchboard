# Plan inputs — feedback 1, 2 and 4

Simon can complete Start a plan by keyboard and copy part of a suggestion without changing his answer.

- PIF1 Keep examples visible outside the empty fields, associated with their inputs. Derive the
  folder example for both modes from the configured home on macOS and Linux. If unavailable,
  keep manual entry working. Hide the example and stop offering it on Tab after sign-in expires.
  Never submit example text until the user accepts or enters it.
- PIF2 Plain Tab on either empty path accepts the displayed Projects path and lists its children.
  Keep typed completion and Shift+Tab. Escape then Tab moves forward. Explain the keys beside the field.
  Empty results and failures leave the text editable. No completion starts a plan or creates a folder.
- PIF3 Up and Down navigate visible matches. Enter accepts the highlighted path without submitting.
  While results are loading or visible with no highlight, Enter does nothing.
  Clicking an option still works. Escape closes matches and keeps the text and input focus.
  Another Escape leaves the form open. An outside click closes matches without stealing focus.
- PIF4 Typing, switching modes, dismissing, leaving the field or closing the form invalidates old
  results, even if the same text returns. Ignore duplicate in-flight requests. Preserve home
  confinement, path limits, validation before Start, busy guards and error focus. Treat all input
  literally, including dashes, separators and control characters. Keep New agent unchanged.
- PIF5 Drag-selecting suggestion text allows native copy with Command+C or Ctrl+C and leaves
  the draft and selection intact. A plain click, Enter or Space still chooses the option.
  Preserve existing answer limits, send guards and keyboard focus.
