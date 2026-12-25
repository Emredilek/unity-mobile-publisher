# Apply the profile to the application only. UnityFramework and Pods are separate targets.
require "xcodeproj"

team, uuid, bundle = ARGV
project = Xcodeproj::Project.open("Unity-iPhone.xcodeproj")
app = project.targets.find { |target| target.name == "Unity-iPhone" }
abort "Unity-iPhone application missing" unless app
abort "App extensions require separate profiles" if project.targets.any? { |t| t.product_type == "com.apple.product-type.app-extension" }

attrs = project.root_object.attributes["TargetAttributes"] ||= {}
attrs[app.uuid] ||= {}
attrs[app.uuid]["ProvisioningStyle"] = "Manual"
attrs[app.uuid]["DevelopmentTeam"] = team
app.build_configurations.each do |config|
  settings = config.build_settings
  abort "Unexpected Xcode bundle ID" unless settings["PRODUCT_BUNDLE_IDENTIFIER"] == bundle
  settings.delete_if { |k, _| k.match?(/\A(CODE_SIGN_IDENTITY|PROVISIONING_PROFILE(_SPECIFIER)?|DEVELOPMENT_TEAM)(\[.*\])?\z/) }
  settings["DEVELOPMENT_TEAM"] = team
  settings["CODE_SIGN_STYLE"] = "Manual"
  settings["CODE_SIGN_IDENTITY"] = "Apple Distribution"
  settings["PROVISIONING_PROFILE"] = uuid
end
project.save
