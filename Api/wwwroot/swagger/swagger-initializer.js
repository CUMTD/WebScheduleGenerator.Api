window.onload = function () {
	window.ui = SwaggerUIBundle({
		url: "/swagger/v1.0/swagger.json",
		dom_id: "#swagger-ui",
		presets: [SwaggerUIBundle.presets.apis, SwaggerUIStandalonePreset],
		layout: "StandaloneLayout",
		docExpansion: "list",
		displayRequestDuration: true,
		syntaxHighlight: false
	});
};
