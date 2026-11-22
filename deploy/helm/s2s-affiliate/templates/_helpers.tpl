{{- define "s2s.namespace" -}}
{{- default .Release.Namespace .Values.namespace -}}
{{- end -}}

{{- define "s2s.migrationImage" -}}
{{- if .Values.migration.imageDigest -}}
{{ .Values.imageRegistry }}/{{ .Values.migration.imageRepository }}@{{ .Values.migration.imageDigest }}
{{- else -}}
{{ .Values.imageRegistry }}/{{ .Values.migration.imageRepository }}:{{ default .Values.imageTag .Values.migration.imageTag }}
{{- end -}}
{{- end -}}

{{- define "s2s.workloadImage" -}}
{{- $digest := index (default dict .root.Values.imageDigests) .name -}}
{{- if $digest -}}
{{ .root.Values.imageRegistry }}/s2s/{{ .name }}@{{ $digest }}
{{- else -}}
{{ .root.Values.imageRegistry }}/s2s/{{ .name }}:{{ default .root.Values.imageTag (index .root.Values.imageTags .name) }}
{{- end -}}
{{- end -}}
