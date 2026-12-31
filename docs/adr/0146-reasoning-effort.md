# 0146. Choose reasoning effort separately for advice and navigation

Extend ADR 0143. Auto preserves the effort from the validated task plan, including
for existing settings files. Advice and Chat share one preference. Navigation
has its own preference. The host applies a supported manual choice at turn/start
and separates cached advisors by effective override.

Automatic model selection offers the combined levels from eligible account
models. Check support again against the actual selected model on every request.
When support is missing, use the task plan without switching models or retrying.
The worker protocol and model selection rules are unchanged.
