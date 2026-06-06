import os
import zipfile

zip_path = 'DrillSergeantFunctions/publish.zip'
publish_dir = 'DrillSergeantFunctions/publish'

if os.path.exists(zip_path):
    os.remove(zip_path)

print(f"Zipping {publish_dir} to {zip_path}...")

with zipfile.ZipFile(zip_path, 'w', zipfile.ZIP_DEFLATED) as zipf:
    for root, dirs, files in os.walk(publish_dir):
        for file in files:
            abs_path = os.path.join(root, file)
            rel_path = os.path.relpath(abs_path, publish_dir)
            zip_entry_name = rel_path.replace('\\', '/')
            
            # Read file data
            with open(abs_path, 'rb') as f:
                data = f.read()
                
            info = zipfile.ZipInfo(zip_entry_name)
            # Set Unix file permissions (0o100755 for executable, 0o100644 for regular files)
            # These attributes need to be shifted left by 16 bits
            if zip_entry_name == 'binaries/ffmpeg':
                info.external_attr = 0o100755 << 16
                print(f" -> Setting executable permissions for: {zip_entry_name}")
            else:
                info.external_attr = 0o100644 << 16
                
            zipf.writestr(info, data)

print("Zipping completed successfully!")
