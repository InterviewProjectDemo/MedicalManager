# Production rollback — voice duplex, 17 December 2026

Taken before the deploy that keeps duplex mic audio during video visits and family calls. The image below was the healthy task on ECS before `:latest` moved. Restoring it brings back the prior call audio path without the WebKit `play-and-record` duplex session fix.

| | |
| --- | --- |
| Date | 2026-12-17 |
| Account / region | 041755786175 / us-east-1 |
| Cluster | medicalmanager |
| Service | medicalmanager-app |
| Task definition at backup | `medicalmanager-app:12` |
| Running task at backup | `arn:aws:ecs:us-east-1:041755786175:task/medicalmanager/27ae8bd6625d4307bb4018dbfad88479` |
| ECR repository | medicalmanager |
| Backup tag | `backup-20261217-pre-voice-duplex` |
| Image digest | `sha256:8aafd846072e8e0bfcaafb62514bc31bdb1c74021274a8dba898f1cac7de2fd1` |
| Git branch | `registration-update-video-instruction-added` |
| Feature commit | `9e5df5b` |

The task definition names `medicalmanager:latest`. After this deploy, `:latest` is a different image, so pointing the service at task definition revision 12 does not restore this build. Restore the backup tag instead. That registers a new task definition whose container image is the backup tag, then starts a new deployment. Other stack parameters stay at their previous values. Do not deregister task definitions or delete the backup image.

From the repo root, with the AWS CLI:

```powershell
$aws = "aws"
$image = "041755786175.dkr.ecr.us-east-1.amazonaws.com/medicalmanager:backup-20261217-pre-voice-duplex"

& $aws cloudformation deploy `
  --region us-east-1 `
  --stack-name medicalmanager `
  --template-file aws\cloudformation.yml `
  --capabilities CAPABILITY_NAMED_IAM `
  --parameter-overrides "ImageUri=$image"

& $aws ecs update-service `
  --region us-east-1 `
  --cluster medicalmanager `
  --service medicalmanager-app `
  --force-new-deployment
```

Confirm the new running task is HEALTHY and its image digest is `sha256:8aafd846072e8e0bfcaafb62514bc31bdb1c74021274a8dba898f1cac7de2fd1`.

The feature commit message is "Keep duplex mic audio during video visits and family calls. (#1)" To return the git branch to the code that was in production before this deploy, check out `ad1603f`. Leave the backup image in ECR either way. The older image `backup-20261215-pre-care-guides` is unchanged.
