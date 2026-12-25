import java.io.InputStream;
import java.io.OutputStream;
import java.security.MessageDigest;
import java.security.cert.X509Certificate;
import java.util.HexFormat;
import java.util.jar.JarFile;
import java.util.jar.JarEntry;

/** Run with JDK 17+. JAR signature validation is performed by the JDK as each entry is read. */
class CheckBundle {
    public static void main(String[] args) throws Exception {
        boolean manifest = false;
        try (var jar = new JarFile(args[0], true)) {
            var entries = jar.entries();
            while (entries.hasMoreElements()) {
                JarEntry entry = entries.nextElement();
                String name = entry.getName();
                if (entry.isDirectory() || name.matches("(?i)META-INF/(MANIFEST\\.MF|[^/]+\\.(SF|RSA|DSA|EC)|SIG-[^/]+)"))
                    continue;
                try (InputStream in = jar.getInputStream(entry)) {
                    in.transferTo(OutputStream.nullOutputStream());
                }
                var signers = entry.getCodeSigners();
                if (signers == null || signers.length != 1)
                    throw new SecurityException("Expected a single upload signer on each bundle entry.");
                var cert = (X509Certificate) signers[0].getSignerCertPath().getCertificates().get(0);
                cert.checkValidity();
                var digest = MessageDigest.getInstance("SHA-256").digest(cert.getEncoded());
                if (!HexFormat.of().formatHex(digest).equalsIgnoreCase(args[1]))
                    throw new SecurityException("Upload certificate mismatch.");
                if (name.equals("base/manifest/AndroidManifest.xml")) manifest = true;
            }
        }
        if (!manifest) throw new SecurityException("Expected an Android App Bundle.");
    }
}
